using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Sync;

/// <summary>동기화가 안 됐다. Message 는 화면에 그대로 띄울 수 있는 말</summary>
public sealed class SyncException(string message, bool gone = false, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>묶음이 지워졌거나 열쇠가 안 맞는다 — 다시 해 봐야 소용없고 새로 연결해야 한다</summary>
    public bool Gone { get; } = gone;
}

/// <summary>동기화 서버(server/)와 말하는 곳. 잠그고 푸는 것까지 여기서 한다. 뭘 언제 보낼지는 SyncLink</summary>
public sealed class SyncServer(string address, SyncKey key)
{
    /// <summary>한 뭉치에 담을 변경 수와 글 크기. 서버가 받는 한도(1MB)보다 넉넉히 작게</summary>
    private const int MaxCount = 500;
    private const int MaxBytes = 600_000;

    private const string BatchKind = "batch";
    private const string PairKind = "pair";

    private static readonly HttpClient http = MakeClient();

    private readonly string root = Clean(address);

    public string Address => root;
    public SyncKey Key => key;

    private static HttpClient MakeClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name + "/1.0");
        return client;
    }

    /// <summary>암호문이라도 토큰은 그대로 나가니 https 만. 이 컴퓨터에서 시험할 때만 http 를 봐준다</summary>
    private static string Clean(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback)
            ? uri.GetLeftPart(UriPartial.Authority) : throw new SyncException("서버 주소가 이상해");

    private sealed class Page
    {
        public sealed class Item
        {
            [JsonPropertyName("seq")] public long Seq { get; set; }
            [JsonPropertyName("data")] public byte[] Data { get; set; } = [];
        }

        [JsonPropertyName("items")] public List<Item> Items { get; set; } = new();
        [JsonPropertyName("more")] public bool More { get; set; }
    }

    private static async Task<HttpResponseMessage> Send(HttpMethod method, string url, string? token, byte[]? body, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(method, url);
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null)
            request.Content = new ByteArrayContent(body);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, stop);
        }
        catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException && !stop.IsCancellationRequested)
        {
            throw new SyncException("동기화 서버에 못 닿았어", inner: e);
        }
        if (response.IsSuccessStatusCode)
            return response;
        var status = response.StatusCode;
        response.Dispose();
        throw status switch
        {
            HttpStatusCode.NotFound or HttpStatusCode.Forbidden => new SyncException("연결이 끊겼어. 기기를 다시 연결해 줘", true),
            HttpStatusCode.InsufficientStorage => new SyncException("동기화 서버의 자리가 다 찼어"),
            _ => new SyncException("동기화 서버 오류 (" + (int)status + ")"),
        };
    }

    private Task<HttpResponseMessage> Room(HttpMethod method, string path, byte[]? body, CancellationToken stop) =>
        Send(method, root + "/rooms/" + key.Room + path, key.Token, body, stop);

    public async Task Create(CancellationToken stop = default) => (await Room(HttpMethod.Put, "", null, stop)).Dispose();

    /// <summary>묶음째 지운다. 기기에 있는 기록은 그대로 남는다</summary>
    public async Task Delete(CancellationToken stop = default) => (await Room(HttpMethod.Delete, "", null, stop)).Dispose();

    /// <summary>앞에서부터 한 뭉치만큼 보내고, 어디까지 보냈는지 (마지막 변경의 At)</summary>
    public async Task<string> Push(IReadOnlyList<Change> changes, CancellationToken stop = default)
    {
        var batch = new List<Change>();
        var size = 0;
        foreach (var change in changes)
        {
            size += JsonSerializer.SerializeToUtf8Bytes(change, JsonFiles.Options).Length;
            if (batch.Count > 0 && (batch.Count >= MaxCount || size > MaxBytes))
                break;
            batch.Add(change);
        }
        var body = key.Seal(JsonSerializer.SerializeToUtf8Bytes(batch), BatchKind);
        (await Room(HttpMethod.Post, "/batches", body, stop)).Dispose();
        return batch[^1].At;
    }

    /// <summary>after 뒤에 온 변경들과, 거기까지의 번호. More 면 더 있다</summary>
    public async Task<(List<Change> Changes, long Upto, bool More)> Pull(long after, CancellationToken stop = default)
    {
        using var response = await Room(HttpMethod.Get, "/batches?after=" + after, null, stop);
        try
        {
            var page = await response.Content.ReadFromJsonAsync<Page>(stop) ?? new Page();
            var changes = page.Items.SelectMany(i => JsonSerializer.Deserialize<List<Change>>(key.Open(i.Data, BatchKind))!).ToList();
            return (changes, page.Items.Count > 0 ? page.Items[^1].Seq : after, page.More);
        }
        catch (Exception e) when (e is JsonException or CryptographicException or InvalidDataException or HttpRequestException or IOException)
        {
            throw new SyncException("받은 기록을 못 풀었어", inner: e);
        }
    }

    /// <summary>새 변경이 올 때마다 부른다. 끊길 때까지 안 돌아온다 (끊기면 그냥 돌아오니 바깥에서 쉬었다 다시 부를 것)</summary>
    public async Task Listen(Action onNews, CancellationToken stop)
    {
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + key.Token);
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(30);
        try
        {
            await socket.ConnectAsync(new Uri("ws" + root[4..] + "/rooms/" + key.Room + "/live"), stop);
            onNews(); // 붙기 전에 온 것부터
            var buffer = new byte[64];
            while ((await socket.ReceiveAsync(buffer, stop)).MessageType != WebSocketMessageType.Close)
                onNews();
        }
        catch (Exception e) when (e is WebSocketException or IOException)
        {
            System.Diagnostics.Debug.WriteLine("[sync] 끊김: " + e.Message);
        }
    }

    // ── 새 기기에 넘기기 ──

    /// <summary>QR 로 새 기기에 넘기는 것</summary>
    public sealed class Gift
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        /// <summary>같이 넘길 .env 줄들 (Gemini 키)</summary>
        [JsonPropertyName("env")] public Dictionary<string, string> Env { get; set; } = new();
    }

    private const string LinkHead = "kyubey://pair?s=";

    /// <summary>
    /// 새 기기가 찍을 QR 의 글을 만든다. 묶음 열쇠는 QR 에 안 들어 있다 — QR 엔 한 번만 쓰는 열쇠가 있고,
    /// 그걸로 잠근 것을 서버에 5분 맡겨 둔다. 그래서 QR 사진이 나중에 새어 나가도 쓸모가 없다
    /// </summary>
    public async Task<string> Offer(IReadOnlyDictionary<string, string> env, CancellationToken stop = default)
    {
        var once = SyncKey.Create();
        var gift = new Gift { Key = key.Code, Env = new(env) };
        (await Send(HttpMethod.Put, root + "/pairings/" + once.Room, null, once.Seal(JsonSerializer.SerializeToUtf8Bytes(gift), PairKind), stop)).Dispose();
        return LinkHead + Uri.EscapeDataString(root) + "&k=" + once.Code;
    }

    /// <summary>찍은 QR 로 묶음에 들어간다. 이미 썼거나 5분이 지났으면 SyncException</summary>
    public static async Task<(SyncServer Server, Dictionary<string, string> Env)> Accept(string link, CancellationToken stop = default)
    {
        var cut = link.IndexOf("&k=", StringComparison.Ordinal);
        if (!link.StartsWith(LinkHead, StringComparison.Ordinal) || cut < 0 || SyncKey.Parse(link[(cut + 3)..]) is not { } once)
            throw new SyncException("연결용 QR 이 아니야");
        var root = Clean(Uri.UnescapeDataString(link[LinkHead.Length..cut]));
        try
        {
            using var response = await Send(HttpMethod.Post, root + "/pairings/" + once.Room + "/claim", null, null, stop);
            var gift = JsonSerializer.Deserialize<Gift>(once.Open(await response.Content.ReadAsByteArrayAsync(stop), PairKind))!;
            return (new SyncServer(root, SyncKey.Parse(gift.Key) ?? throw new SyncException("연결용 QR 이 망가졌어")), gift.Env);
        }
        catch (SyncException e) when (e.Gone)
        {
            throw new SyncException("이미 썼거나 5분이 지난 QR 이야. 새로 띄워 줘", inner: e);
        }
        catch (Exception e) when (e is JsonException or CryptographicException)
        {
            throw new SyncException("연결용 QR 이 망가졌어", inner: e);
        }
    }
}
