using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Kyubey.Core;

namespace Kyubey.Share;

/// <summary>
/// 같은 와이파이 안에서 폰이랑 파일을 주고받는 임시 웹서버 (Java 판 LanShare).
///
/// 보내기: 고른 파일을 붙들고 있다가 폰이 주소로 들어오면 내려준다.
/// 받기: 폰에 올리기 화면을 띄워주고, 올라온 걸 다운로드 폴더에 떨군다.
/// 주소 안에는 매번 새로 뽑은 토큰이 들어가서, 토큰이 안 맞으면 404 다. 창을 닫으면 서버도 같이 내려간다.
///
/// HttpListener 는 관리자 권한 없이 남의 기기 요청을 못 받아서, TcpListener 위에 HTTP/1.1 을 최소한만 짜 올렸다
/// (GET · HEAD · Content-Length 가 붙은 PUT). 콜백(Listener)은 뒤 스레드에서 불린다.
/// </summary>
public sealed class LanShare : IDisposable
{
    public interface IListener
    {
        void OnProgress(string name, long done, long total);
        void OnDone(string name, string saved);
        void OnFailed(string name, string message);
    }

    private const long ProgressIntervalMs = 150;
    private const int CopyBuffer = 64 * 1024;
    private const int NameLimit = 120;

    private static readonly HashSet<string> reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly TcpListener server;
    private readonly IListener listener;
    private readonly string token;
    private readonly Func<Request, Task> route;
    private readonly CancellationTokenSource stop = new();
    private int closed;

    /// <summary>폰 카메라로 찍을 주소 — QR 에 담기는 것도 이 값이다</summary>
    public string Url { get; }

    private LanShare(IListener listener, Func<LanShare, Func<Request, Task>> route, bool trailingSlash)
    {
        this.listener = listener;
        token = Token();
        server = new TcpListener(IPAddress.Any, 0);
        server.Start();
        var port = ((IPEndPoint)server.LocalEndpoint).Port;
        Url = "http://" + LanIp() + ":" + port + "/" + token + (trailingSlash ? "/" : "");
        this.route = route(this);
        _ = Task.Run(Accept);
    }

    // ── 열기 ──

    /// <summary>고른 파일을 폰이 받아가게 내건다. 한 개면 주소가 곧 그 파일, 여러 개면 목록 화면이 먼저 뜬다</summary>
    public static LanShare Send(IReadOnlyList<string> files, IListener listener)
    {
        var picked = files.ToList();
        if (picked.Count == 0)
            throw new IOException("보낼 파일이 없어");
        return new LanShare(listener, share => async req =>
        {
            if (req.Method != "GET" && req.Method != "HEAD")
            {
                await req.Text(405, "GET 만 받아");
                return;
            }
            if (req.Rest is "" or "/")
            {
                if (picked.Count == 1)
                    await share.Serve(req, picked[0], req.Method == "HEAD");
                else
                    await req.Html(Pages.FileList(share.token, picked));
                return;
            }
            var index = Index(req.Rest);
            if (index < 0 || index >= picked.Count)
            {
                await req.Text(404, "없는 파일이야");
                return;
            }
            await share.Serve(req, picked[index], req.Method == "HEAD");
        }, picked.Count != 1);
    }

    /// <summary>폰에서 올린 파일을 받아 dir 에 떨군다 (보통 다운로드 폴더)</summary>
    public static LanShare Receive(string dir, IListener listener)
    {
        Directory.CreateDirectory(dir);
        return new LanShare(listener, share => async req =>
        {
            if (req.Rest is "" or "/")
            {
                if (req.Method != "GET")
                {
                    await req.Text(405, "GET 만 받아");
                    return;
                }
                await req.Html(Pages.Upload(share.token));
                return;
            }
            if (req.Rest == "/up")
            {
                if (req.Method != "PUT")
                {
                    await req.Text(405, "PUT 으로 올려줘");
                    return;
                }
                await share.Store(req, dir);
                return;
            }
            await req.Text(404, "없는 주소야");
        }, false);
    }

    /// <summary>서버를 내린다 — 창을 닫을 때 반드시</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref closed, 1) == 1)
            return;
        stop.Cancel();
        try
        {
            server.Stop();
        }
        catch (Exception)
        {
        }
    }

    private async Task Accept()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await server.AcceptTcpClientAsync(stop.Token);
            }
            catch (Exception)
            {
                return;
            }
            _ = Task.Run(() => Handle(client));
        }
    }

    private async Task Handle(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                // 한 연결에 요청 하나 — 응답마다 Connection: close 를 단다
                var req = await Request.Read(stream);
                if (req == null)
                    return;
                var prefix = "/" + token;
                if (!req.Path.StartsWith(prefix, StringComparison.Ordinal) || (req.Path.Length > prefix.Length && req.Path[prefix.Length] != '/'))
                {
                    await req.Text(404, "여긴 아무것도 없어");
                    return;
                }
                req.Rest = req.Path[prefix.Length..];
                await route(req);
            }
            catch (Exception e)
            {
                System.Diagnostics.Debug.WriteLine("[share] " + e.Message);
            }
        }
    }

    // ── 주고받기 ──

    private async Task Serve(Request req, string file, bool headOnly)
    {
        if (!File.Exists(file))
        {
            await req.Text(404, "파일이 사라졌어");
            return;
        }
        var name = Path.GetFileName(file);
        var total = new FileInfo(file).Length;
        var head = "HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\n"
            + "Content-Disposition: " + Disposition(name) + "\r\nCache-Control: no-store\r\n"
            + "Content-Length: " + total + "\r\nConnection: close\r\n\r\n";
        var bytes = Encoding.ASCII.GetBytes(head);
        await req.Net.WriteAsync(bytes);
        if (headOnly)
            return;
        long sent = 0;
        try
        {
            await using var input = File.OpenRead(file);
            sent = await Copy(input, req.Net, name, total);
        }
        catch (Exception)
        {
            listener.OnFailed(name, "보내다 끊겼어 (" + Human(sent) + " / " + Human(total) + ")");
            return;
        }
        listener.OnDone(name, file);
    }

    private async Task Store(Request req, string dir)
    {
        var name = SafeName(req.Query("n"));
        var total = req.ContentLength;
        var part = Path.Combine(dir, ".widget-" + Guid.NewGuid().ToString("N")[..8] + ".part");
        long got = 0;
        try
        {
            await using (var output = File.Create(part))
                got = await Copy(req.Body(), output, name, total);
            if (total >= 0 && got < total)
                throw new IOException("덜 왔어");
        }
        catch (Exception)
        {
            TryDelete(part);
            listener.OnFailed(name, "받다 끊겼어 (" + Human(got) + ")");
            await SafeText(req, 500, "끊겼어");
            return;
        }

        var saved = Unique(dir, name);
        try
        {
            File.Move(part, saved);
        }
        catch (Exception e)
        {
            TryDelete(part);
            listener.OnFailed(name, "저장에 실패했어: " + e.Message);
            await SafeText(req, 500, "저장 실패");
            return;
        }
        listener.OnDone(name, saved);
        await req.Text(200, Path.GetFileName(saved));
    }

    private static async Task SafeText(Request req, int status, string body)
    {
        try
        {
            await req.Text(status, body);
        }
        catch (Exception)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
        }
    }

    private async Task<long> Copy(Stream input, Stream output, string name, long total)
    {
        var buffer = new byte[CopyBuffer];
        long done = 0;
        long lastReport = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, stop.Token)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), stop.Token);
            done += read;
            var now = Days.NowMs();
            if (now - lastReport >= ProgressIntervalMs)
            {
                lastReport = now;
                listener.OnProgress(name, done, total);
            }
        }
        await output.FlushAsync();
        listener.OnProgress(name, done, total <= 0 ? done : total);
        return done;
    }

    // ── 요청 하나 ──

    private sealed class Request
    {
        public required NetworkStream Net;
        public required string Method;
        public required string Path;
        public string RawQuery = "";
        public string Rest = "";
        public long ContentLength = -1;
        /// <summary>머리를 읽다 같이 따라온 몸통 앞부분</summary>
        public byte[] Leftover = Array.Empty<byte>();

        public static async Task<Request?> Read(NetworkStream stream)
        {
            var buffer = new byte[16 * 1024];
            var filled = 0;
            var end = -1;
            while (end < 0)
            {
                if (filled == buffer.Length)
                    return null;
                var read = await stream.ReadAsync(buffer.AsMemory(filled));
                if (read <= 0)
                    return null;
                filled += read;
                end = IndexOf(buffer, filled, "\r\n\r\n"u8);
            }
            var head = Encoding.UTF8.GetString(buffer, 0, end).Split("\r\n");
            var first = head[0].Split(' ');
            if (first.Length < 2)
                return null;
            var target = first[1];
            var q = target.IndexOf('?');
            var req = new Request
            {
                Net = stream,
                Method = first[0].ToUpperInvariant(),
                Path = Uri.UnescapeDataString(q < 0 ? target : target[..q]),
                RawQuery = q < 0 ? "" : target[(q + 1)..],
                Leftover = buffer[(end + 4)..filled],
            };
            foreach (var line in head.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon > 0 && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                    && long.TryParse(line[(colon + 1)..].Trim(), out var length))
                    req.ContentLength = length;
            }
            return req;
        }

        private static int IndexOf(byte[] data, int count, ReadOnlySpan<byte> needle) =>
            data.AsSpan(0, count).IndexOf(needle);

        public string? Query(string key)
        {
            foreach (var pair in RawQuery.Split('&'))
            {
                var eq = pair.IndexOf('=');
                if (eq > 0 && pair[..eq] == key)
                    return Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            }
            return null;
        }

        /// <summary>몸통 — 이미 읽은 앞부분부터, Content-Length 만큼만</summary>
        public Stream Body() => new BodyStream(this);

        public Task Html(string body) => Respond(200, "text/html; charset=UTF-8", body);

        public Task Text(int status, string body) => Respond(status, "text/plain; charset=UTF-8", body);

        private async Task Respond(int status, string type, string body)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            var reason = status switch { 200 => "OK", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
            var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nCache-Control: no-store\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
            await Net.WriteAsync(Encoding.ASCII.GetBytes(head));
            await Net.WriteAsync(bytes);
            await Net.FlushAsync();
        }
    }

    private sealed class BodyStream : Stream
    {
        private readonly Request req;
        private int leftoverAt;
        private long remaining;

        public BodyStream(Request req)
        {
            this.req = req;
            remaining = req.ContentLength < 0 ? long.MaxValue : req.ContentLength;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            if (remaining <= 0)
                return 0;
            var max = (int)Math.Min(buffer.Length, remaining);
            int read;
            if (leftoverAt < req.Leftover.Length)
            {
                read = Math.Min(max, req.Leftover.Length - leftoverAt);
                req.Leftover.AsMemory(leftoverAt, read).CopyTo(buffer);
                leftoverAt += read;
            }
            else
            {
                read = await req.Net.ReadAsync(buffer[..max], cancel);
            }
            remaining -= read;
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // ── 자잘한 것들 ──

    /// <summary>
    /// 폰이 찾아올 수 있는 내 주소. 공유기 쪽으로 나가는 길을 물어보는 게 제일 정확하다 —
    /// 가짜 랜카드(VMware · WSL · VPN)가 여럿 꽂혀 있어도 진짜로 쓰는 걸 집어준다
    /// </summary>
    internal static string LanIp()
    {
        try
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect("8.8.8.8", 53);
            if (probe.LocalEndPoint is IPEndPoint { Address: var local } && !IPAddress.IsLoopback(local) && !local.Equals(IPAddress.Any))
                return local.ToString();
        }
        catch (Exception)
        {
        }
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            foreach (var address in nic.GetIPProperties().UnicastAddresses)
            {
                var ip = address.Address;
                if (ip.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                var b = ip.GetAddressBytes();
                if (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168))
                    return ip.ToString();
            }
        }
        throw new IOException("와이파이(랜) 주소를 못 찾았어. 네트워크에 연결돼 있는지 봐줘");
    }

    private static string Token() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(9)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static int Index(string rest)
    {
        var first = rest[1..];
        var slash = first.IndexOf('/');
        if (slash >= 0)
            first = first[..slash];
        return int.TryParse(first, out var i) ? i : -1;
    }

    private static string Disposition(string name)
    {
        var ascii = new string(name.Select(c => c < 0x20 || c > 0x7E || c == '\\' || c == '"' ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(ascii))
            ascii = "file";
        return "attachment; filename=\"" + ascii + "\"; filename*=UTF-8''" + Uri.EscapeDataString(name);
    }

    /// <summary>폰이 보내온 이름을 그대로 믿지 않는다 — 경로 · 윈도우가 싫어하는 글자 · 장치 이름을 걸러낸다</summary>
    internal static string SafeName(string? raw)
    {
        var name = raw?.Trim() ?? "";
        var cut = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
        if (cut >= 0)
            name = name[(cut + 1)..];
        name = new string(name.Select(c => c < 0x20 || "<>:\"|?*".Contains(c) ? '_' : c).ToArray());
        name = name.TrimEnd('.', ' ');
        if (name.Length == 0 || name == "..")
            name = "받은 파일";
        var stem = Stem(name);
        var ext = name[stem.Length..];
        if (reserved.Contains(stem))
            name = "_" + name;
        if (name.Length > NameLimit)
            name = stem[..Math.Max(1, NameLimit - ext.Length)] + ext;
        return name;
    }

    /// <summary>같은 이름이 이미 있으면 "사진 (1).jpg" 처럼 번호를 붙인다</summary>
    internal static string Unique(string dir, string name)
    {
        var target = Path.Combine(dir, name);
        if (!File.Exists(target))
            return target;
        var stem = Stem(name);
        var ext = name[stem.Length..];
        for (var i = 1; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate))
                return candidate;
        }
        return Path.Combine(dir, $"{stem} ({Days.NowMs()}){ext}");
    }

    private static string Stem(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    /// <summary>1.4 MB 처럼 읽기 좋게</summary>
    public static string Human(long bytes)
    {
        if (bytes < 1024)
            return bytes + " B";
        string[] units = { "KB", "MB", "GB", "TB" };
        double value = bytes;
        var unit = -1;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return string.Format(CultureInfo.InvariantCulture, value < 10 ? "{0:0.0} {1}" : "{0:0} {1}", value, units[unit]);
    }
}

/// <summary>폰 브라우저에 뜨는 화면들 (Java 판 Pages) — 틀은 resources/web/*.html 이고 빈칸만 채운다</summary>
internal static class Pages
{
    public static string Upload(string token) => Read("upload.html").Replace("{{TOKEN}}", token);

    public static string FileList(string token, List<string> files)
    {
        var rows = new StringBuilder();
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            rows.Append("<li><a href=\"/").Append(token).Append('/').Append(i).Append("\">")
                .Append("<span class=\"name\">").Append(Escape(Path.GetFileName(file))).Append("</span>")
                .Append("<span class=\"size\">").Append(LanShare.Human(new FileInfo(file).Length)).Append("</span>")
                .Append("</a></li>\n");
        }
        return Read("files.html").Replace("{{COUNT}}", files.Count.ToString()).Replace("{{ROWS}}", rows.ToString());
    }

    private static string Escape(string raw) =>
        raw.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string Read(string name) => File.ReadAllText(Path.Combine(Paths.Resources, "web", name), Encoding.UTF8);
}

/// <summary>폰에서 받은 파일을 떨구는 곳 — 윈도우 다운로드 폴더 (옮겨 뒀으면 옮긴 자리)</summary>
internal static partial class Downloads
{
    private static readonly Guid folder = new("374DE290-123F-4565-9164-39C4925E467B");

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token, out IntPtr path);

    public static string Dir()
    {
        try
        {
            if (SHGetKnownFolderPath(folder, 0, IntPtr.Zero, out var raw) == 0)
            {
                var path = Marshal.PtrToStringUni(raw);
                Marshal.FreeCoTaskMem(raw);
                if (path != null && Directory.Exists(path))
                    return path;
            }
        }
        catch (Exception)
        {
        }
        var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(home);
        return home;
    }
}
