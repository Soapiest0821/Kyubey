using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kyubey.Chat;
using Kyubey.Core;
using Kyubey.Sync;
using Kyubey.Todo;

namespace Kyubey;

/// <summary>
/// 기기 여러 대가 따로 고친 기록이 하나로 맞춰지는지 (SelfTest 가 부른다). 지금 기록의 사본으로만 한다.
/// 기기마다 아무거나 고치고, 변경을 늦게 · 겹쳐서 주고받은 뒤, 다 받고 나면 파일이 똑같아야 한다.
/// </summary>
internal static class SyncTest
{
    /// <summary>합치는 규칙을 고쳤으면 KYUBEY_SYNC_ROUNDS 로 더 많이 돌려 볼 것</summary>
    private static readonly int Rounds = int.TryParse(Environment.GetEnvironmentVariable("KYUBEY_SYNC_ROUNDS"), out var n) ? n : 4;
    private const string Who = "yuuka";
    private const string DayDoc = "todo/2027-01-02.json";

    /// <summary>흉내 낸 서버 — 받은 차례대로 쌓고, 기기마다 어디까지 가져갔는지만 안다</summary>
    private sealed class Server
    {
        public readonly List<string> Log = new();
    }

    private sealed class Device
    {
        public required string Root { get; init; }
        public required SyncFolder Sync { get; set; }
        public int Pulled;
        public string State => Root + ".sync.json";
        public string PathOf(string doc) => Path.Combine(Root, doc);
        public string Chat => PathOf($"partners/{Who}/chat.json");
        public string Liking => PathOf($"partners/{Who}/affection.json");
    }

    public static string Run(string dir)
    {
        try
        {
            Parallel.For(0, Rounds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed => Round(Path.Combine(dir, "r" + seed), new Random(seed), seed));
            Cases(Path.Combine(dir, "cases"));
            Keys();
            var address = Environment.GetEnvironmentVariable("KYUBEY_SYNC_SERVER");
            if (!string.IsNullOrEmpty(address))
                Task.Run(() => WithServer(Path.Combine(dir, "server"), address)).GetAwaiter().GetResult();
            Directory.Delete(dir, true);
            return string.IsNullOrEmpty(address) ? "ok (서버는 안 봄)" : "ok (서버까지)";
        }
        catch (Exception e)
        {
            return "BAD " + e;
        }
    }

    private static void Check(bool ok, string what)
    {
        if (!ok)
            throw new InvalidOperationException(what);
    }

    // ── 아무거나 ──

    private static void Round(string dir, Random random, int seed)
    {
        var server = new Server();
        var devices = Devices(dir, server, 3);
        var start = new Affection(devices[0].Liking).Load();
        var moved = 0;
        var said = new HashSet<string>();
        var removed = new HashSet<string>();
        for (var step = 0; step < 60; step++)
        {
            var d = devices[random.Next(devices.Length)];
            switch (random.Next(9))
            {
                case 0 or 1:
                    Edit(d, l => { var line = new ChatHistory.Line(random.Next(2) == 0, $"말 {seed}-{step}", Days.NowMs()); l.Add(line); said.Add(line.Id); });
                    break;
                case 2:
                    Edit(d, l => Pick(l, random).Reaction = "❤" + step);
                    break;
                case 3:
                    Edit(d, l => { var line = Pick(l, random); line.Text = "고침 " + step; line.Edited = true; });
                    break;
                case 4:
                    Edit(d, l => { var line = Pick(l, random); l.Remove(line); removed.Add(line.Id); });
                    break;
                case 5:
                    var delta = random.Next(-9, 10);
                    var affection = new Affection(d.Liking);
                    affection.ChangeTo(affection.Load() + delta, delta, "이유 " + step);
                    moved += delta;
                    break;
                case 6:
                    Todos(d, t => t.Insert(random.Next(t.Count + 1), new TodoStore.Todo { Id = $"t{seed}-{step}", Content = "할 일 " + step }));
                    break;
                case 7:
                    Todos(d, t => { if (t.Count > 0) { var todo = t[random.Next(t.Count)]; if (random.Next(3) == 0) t.Remove(todo); else todo.Done = !todo.Done; } });
                    break;
                default:
                    new WorkingMemory(d.PathOf($"partners/{Who}/memo.json")).Save("- [평생] 기억 " + step, step);
                    break;
            }
            // 켜고 끄고, 늦게 보내고, 받은 걸 또 받고
            if (random.Next(3) == 0)
                d.Sync = new SyncFolder(d.Root, d.State);
            if (random.Next(3) == 0)
                Push(d, server, random.Next(4) == 0);
            if (random.Next(3) == 0)
                Pull(d, server, random.Next(20));
        }
        SettleAll(devices, server);
        Same(devices, "seed " + seed);

        Check(new Affection(devices[0].Liking).Load() == start + moved, $"seed {seed}: 호감도 {start}{moved:+0;-0} 이 아님");
        var left = Lines(devices[0]).Select(l => l.Id).ToHashSet();
        Check(said.Except(removed).All(left.Contains), $"seed {seed}: 없어진 말이 있음");
        Check(!removed.Any(left.Contains), $"seed {seed}: 지운 말이 살아남");
    }

    // ── 꼭 봐야 할 것 ──

    private static void Cases(string dir)
    {
        var server = new Server();
        var devices = Devices(dir, server, 2);
        var (pc, phone) = (devices[0], devices[1]);

        // 처음 연결한 폰은 PC 와 똑같아진다
        Same(devices, "첫 연결");

        // 잘 갔다는 답을 못 받아 같은 변경을 또 보내도 호감도는 한 번만 오른다
        var liking = new Affection(pc.Liking).Load();
        var bump = new Affection(pc.Liking);
        bump.ChangeTo(bump.Load() + 7, 7, "또 보냄");
        Push(pc, server, true);
        // 호감도 변경이 맨 끝에 오게 — 끝의 것만 다시 와도 걸러야 한다
        var sum = server.Log.FindLastIndex(c => c.Contains("\"add\""));
        phone.Sync.Receive(server.Log.Skip(phone.Pulled).Take(sum + 1 - phone.Pulled).Select(Parse));
        phone.Pulled = sum;
        SettleAll(devices, server);
        Check(new Affection(phone.Liking).Load() == liking + 7, "또 받은 호감도가 두 번 오름");

        // 300줄을 넘겨 밀려난 말은 지운 게 아니다 — 최근 말을 지우면 그 자리로 돌아온다
        for (var i = 0; i < 4; i++)
            Edit(pc, l => l.AddRange(Enumerable.Range(0, 80).Select(n => new ChatHistory.Line(true, "채우기 " + n, Days.NowMs()))), true);
        Edit(pc, l => l.RemoveRange(l.Count - 5, 5));
        SettleAll(devices, server);
        Edit(phone, l => l.Add(new ChatHistory.Line(true, "하나 더", Days.NowMs())));
        SettleAll(devices, server);
        Check(Lines(pc).Count == 300, "밀려난 말을 지운 걸로 침: " + Lines(pc).Count);

        // 채팅을 지우면 진작에 밀려난 말까지 안 떠오른다. 그 사이 폰에서 한 말은 남는다
        for (var i = 0; i < 40; i++)
            Edit(pc, l => l.Add(new ChatHistory.Line(true, "밀어내기 " + i, Days.NowMs())), true);
        SettleAll(devices, server);
        Edit(phone, l => l.Add(new ChatHistory.Line(true, "못 보고 지운 말", Days.NowMs())));
        Edit(pc, l => l.Clear());
        SettleAll(devices, server);
        Same(devices, "채팅 삭제");
        Check(Lines(pc).Select(l => l.Text).SequenceEqual(["못 보고 지운 말"]), "채팅 삭제 뒤 남은 말이 다름");

        // 한쪽은 지우고 한쪽은 고쳤으면 지운 게 이긴다
        Edit(pc, l => l.Clear());
        Edit(phone, l => l[0].Reaction = "👍");
        SettleAll(devices, server);
        Check(Lines(pc).Count == 0 && Lines(phone).Count == 0, "지운 말이 반응 때문에 살아남");

        // 뺀 할 일을 되돌리면 같은 id 로 살아나고, 이 기기만의 칸은 안 건너간다
        Todos(pc, t => { t.Clear(); t.Add(new TodoStore.Todo { Id = "undo", Content = "되돌리기", WatchFile = @"C:\secret.docx" }); });
        SettleAll(devices, server);
        Check(!File.ReadAllText(phone.PathOf(DayDoc)).Contains("secret") && !server.Log.Any(c => c.Contains("secret")), "지켜볼 파일이 새어 나감");
        Todos(phone, t => t[0].Done = true);
        SettleAll(devices, server);
        Check(File.ReadAllText(pc.PathOf(DayDoc)).Contains("secret"), "받다가 지켜볼 파일이 없어짐");
        TodoStore.Todo? kept = null;
        Todos(pc, t => { kept = t[0]; t.Clear(); });
        SettleAll(devices, server);
        Check(!File.Exists(phone.PathOf(DayDoc)), "뺀 할 일이 폰에 남음");
        Todos(pc, t => t.Add(kept!));
        SettleAll(devices, server);
        Same(devices, "되돌리기");
        Check(File.ReadAllText(phone.PathOf(DayDoc)).Contains("되돌리기"), "되돌린 할 일이 안 옴");

        // 합치고 파일을 쓰기 직전에 꺼져도 호감도가 두 번 안 오른다
        var before = new Affection(pc.Liking).Load();
        new Affection(pc.Liking).ChangeTo(before + 5, 5, "꺼짐");
        Push(pc, server, false);
        using (File.Open(phone.Liking, FileMode.Open, FileAccess.Read, FileShare.Read))
            Pull(phone, server, int.MaxValue);
        phone.Sync = new SyncFolder(phone.Root, phone.State);
        SettleAll(devices, server);
        Check(new Affection(phone.Liking).Load() == before + 5 && new Affection(pc.Liking).Load() == before + 5, "쓰다 꺼진 뒤 호감도가 틀림");

        // 대화 파일이 없어지거나 깨진 건 지운 게 아니다
        Edit(pc, l => l.Add(new ChatHistory.Line(true, "남을 말", Days.NowMs())));
        SettleAll(devices, server);
        File.WriteAllText(phone.Chat, "{깨짐");
        Check(phone.Sync.Capture() == 0, "깨진 파일이 변경이 됨");
        File.Delete(phone.Chat);
        Check(phone.Sync.Capture() == 0, "없어진 파일이 변경이 됨");

        // 엉뚱한 자리를 가리키는 변경은 파일을 안 만든다
        var bad = new[] { "../evil.json", "partners/../../evil.json", "settings.json", @"todo\..\x.json", "partners/yuuka/chat.json\n" }
            .Select((doc, i) => new Change { At = SyncClock.Next("", "bad", 1000 + i), Doc = doc, Key = "", Born = true, Set = new() { ["a"] = 1 } });
        Check(pc.Sync.Receive(bad).Count == 0, "엉뚱한 파일을 건드림");
    }

    // ── 열쇠 · 서버 ──

    private static void Keys()
    {
        var key = SyncKey.Create();
        Check(SyncKey.Parse(key.Code.ToLowerInvariant().Replace("-", " "))?.Token == key.Token, "복구 코드가 안 돌아옴");
        var typo = key.Code.ToCharArray();
        typo[3] = typo[3] == 'A' ? 'B' : 'A';
        Check(SyncKey.Parse(new string(typo)) == null && SyncKey.Parse(null) == null && SyncKey.Parse("") == null, "틀린 복구 코드를 받음");
        var boxed = key.Seal("안녕"u8.ToArray(), "a");
        Check(key.Open(boxed, "a").AsSpan().SequenceEqual("안녕"u8), "못 풂");
        Refused(() => key.Open(boxed, "b"), "딴 자리에 붙인 걸 풂");
        Refused(() => SyncKey.Create().Open(boxed, "a"), "딴 열쇠로 풀림");
        boxed[^20] ^= 1;
        Refused(() => key.Open(boxed, "a"), "건드린 걸 풂");
        foreach (var bad in new[] { "http://example.com", "ftp://localhost", "", "javascript:1" })
            Refused(() => _ = new SyncServer(bad, key), "이상한 주소를 받음: " + bad);
    }

    private static void Refused(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is SyncException or System.Security.Cryptography.CryptographicException)
        {
            return;
        }
        throw new InvalidOperationException(what);
    }

    private static async Task<SyncException> Fails(Func<Task> action, string what)
    {
        try
        {
            await action();
        }
        catch (SyncException e)
        {
            return e;
        }
        throw new InvalidOperationException(what);
    }

    /// <summary>진짜 서버(server/ 에서 npm run dev)를 사이에 두고 — KYUBEY_SYNC_SERVER 에 주소를 줄 때만</summary>
    private static async Task WithServer(string dir, string address)
    {
        var devices = Devices(dir, new Server(), 2);
        var (pc, phone) = (devices[0], devices[1]);
        Directory.Delete(phone.Root, true);
        Directory.CreateDirectory(phone.Root);
        string Home(Device d) => d.Root + "-link";

        var a = await SyncLink.Start(pc.Root, Home(pc), address);
        await a.Sync();
        var qr = await a.Server.Offer(new Dictionary<string, string> { ["GEMINI_API_KEY"] = "비밀 키" });
        Check(!qr.Contains(a.Server.Key.Code) && !qr.Contains("비밀"), "QR 에 열쇠가 그대로 있음");

        var (server, env) = await SyncServer.Accept(qr);
        Check(env["GEMINI_API_KEY"] == "비밀 키" && server.Key.Token == a.Server.Key.Token, "QR 로 넘긴 게 다름");
        await Fails(() => SyncServer.Accept(qr), "QR 을 두 번 씀");
        await Fails(() => SyncServer.Accept("https://example.com"), "딴 QR 을 받음");

        new ChatPrompt(phone.PathOf($"partners/{Who}/prompt.json")).Load();
        var b = SyncLink.Join(phone.Root, Home(phone), server);
        await b.Sync();
        await a.Sync();
        Same(devices, "서버로 첫 연결");

        // 폰에서 말하면 PC 에 바로 알림이 오고, 받으면 바뀐 파일을 알려 준다
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var news = new SemaphoreSlim(0);
        var listening = a.Server.Listen(() => news.Release(), stop.Token);
        await news.WaitAsync(stop.Token); // 붙었다
        Edit(phone, l => l.Add(new ChatHistory.Line(true, "폰에서 한 말", Days.NowMs())));
        await b.Sync();
        await news.WaitAsync(stop.Token);
        var changed = new List<string>();
        a.OnChanged = changed.AddRange;
        await a.Sync();
        Check(changed.SequenceEqual([$"partners/{Who}/chat.json"]) && Lines(pc)[^1].Text == "폰에서 한 말", "알림 뒤에 안 받아짐: " + string.Join(", ", changed));

        // 둘 다 고치고, 껐다 켜고, 겹쳐 불러도 같아진다
        for (var i = 0; i < 5; i++)
        {
            Edit(pc, l => l.Add(new ChatHistory.Line(true, "PC " + i, Days.NowMs())));
            Edit(phone, l => l.Add(new ChatHistory.Line(false, "폰 " + i, Days.NowMs())));
            await Task.WhenAll(a.Sync(), a.Sync(), b.Sync());
            b = SyncLink.Load(phone.Root, Home(phone))!;
        }
        await a.Sync();
        await b.Sync();
        await a.Sync();
        Same(devices, "서버로 주고받기");

        // 열쇠가 다르면 못 들어간다
        using var http = new HttpClient();
        async Task<int> Status(string method, string path, string? token, int size = -1)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), address.TrimEnd('/') + path);
            if (token != null)
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            if (size >= 0)
                request.Content = new ByteArrayContent(new byte[size]);
            using var response = await http.SendAsync(request);
            return (int)response.StatusCode;
        }
        var room = "/rooms/" + a.Server.Key.Room;
        var (mine, other) = (a.Server.Key.Token, SyncKey.Create().Token);
        foreach (var (method, path) in new[] { ("PUT", ""), ("GET", "/batches?after=0"), ("POST", "/batches"), ("GET", "/live"), ("DELETE", "") })
        {
            Check(await Status(method, room + path, other, method == "POST" ? 1 : -1) == 403, "남의 토큰이 통함: " + method + path);
            Check(await Status(method, room + path, null, method == "POST" ? 1 : -1) == 401, "토큰 없이 통함: " + method + path);
        }
        Check(await Status("POST", room + "/batches", mine, 1024 * 1024 + 1) == 413, "너무 큰 걸 받음");
        Check(await Status("GET", room + "/batches?after=-1", mine) == 400 && await Status("GET", room + "/batches?after=x", mine) == 400, "이상한 번호를 받음");
        Check(await Status("GET", "/rooms/../x", mine) == 404 && await Status("GET", "/", null) == 404, "없는 자리가 열림");

        // 묶음을 지우면 듣던 쪽은 끊기고, 남은 기기는 다시 연결하라는 말을 듣는다. 기록은 남는다
        await a.Server.Delete();
        await listening.WaitAsync(TimeSpan.FromSeconds(10));
        Check((await Fails(() => b.Sync(), "지운 묶음에서 받아짐")).Gone, "지운 묶음인 걸 모름");
        Check(Lines(phone).Count > 0, "묶음을 지우니 기록도 없어짐");

        // 서버가 없으면 못 보낸 걸 들고 있다
        var off = SyncLink.Load(phone.Root, Home(phone))!;
        off.Forget();
        var nowhere = new SyncServer("http://127.0.0.1:9", SyncKey.Create());
        Check(!(await Fails(() => nowhere.Create(), "없는 서버에 닿음")).Gone, "잠깐 안 되는 걸 끊긴 걸로 침");
    }

    // ── 도구 ──

    private static Device[] Devices(string dir, Server server, int count)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, true);
        var devices = Enumerable.Range(0, count).Select(i =>
        {
            var root = Path.Combine(dir, "d" + i);
            Directory.CreateDirectory(root);
            return new Device { Root = root, Sync = new SyncFolder(root, root + ".sync.json") };
        }).ToArray();
        foreach (var file in Directory.EnumerateFiles(Paths.JsonDir, "*.json", SearchOption.AllDirectories))
        {
            var doc = Path.GetRelativePath(Paths.JsonDir, file).Replace('\\', '/');
            if (SyncShape.Of(doc) == null)
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(devices[0].PathOf(doc))!);
            File.Copy(file, devices[0].PathOf(doc));
        }
        if (Lines(devices[0]).Count == 0)
            Edit(devices[0], l => l.AddRange(Enumerable.Range(0, 20).Select(i => new ChatHistory.Line(i % 2 == 0, "처음 " + i, 1000 + i))));
        Push(devices[0], server, false);
        foreach (var d in devices.Skip(1))
        {
            // 새 기기에는 앱이 깔아 둔 빈 파일이 있다
            new ChatPrompt(d.PathOf($"partners/{Who}/prompt.json")).Load();
            d.Sync.Join(server.Log.Select(Parse));
            d.Pulled = server.Log.Count;
        }
        return devices;
    }

    private static Change Parse(string text) => JsonSerializer.Deserialize<Change>(text)!;

    /// <summary>lost 면 보냈는데 잘 갔다는 답을 못 받은 것 — 다음에 또 보낸다</summary>
    private static void Push(Device d, Server server, bool lost)
    {
        d.Sync.Capture();
        var known = server.Log.Count;
        var sending = d.Sync.Outgoing.ToList();
        server.Log.AddRange(sending.Select(c => JsonSerializer.Serialize(c)));
        if (!lost && server.Log.Count > known)
            d.Sync.Sent(sending[^1].At);
    }

    private static void Pull(Device d, Server server, int most)
    {
        var count = Math.Min(most, server.Log.Count - d.Pulled);
        d.Sync.Receive(server.Log.Skip(d.Pulled).Take(count).Select(Parse));
        d.Pulled += count;
    }

    private static void SettleAll(Device[] devices, Server server)
    {
        foreach (var d in devices)
            Push(d, server, false);
        foreach (var d in devices)
            Pull(d, server, int.MaxValue);
        // 받은 걸 제 변경으로 되보내면 끝없이 오간다
        foreach (var d in devices)
            Check(d.Sync.Capture() == 0, "받은 걸 되보냄: " + string.Join(" ", d.Sync.Outgoing.Take(3).Select(c => JsonSerializer.Serialize(c))));
    }

    private static List<ChatHistory.Line> Lines(Device d) => new ChatHistory(d.Chat).Load();

    private static void Edit(Device d, Action<List<ChatHistory.Line>> change, bool capture = false)
    {
        var store = new ChatHistory(d.Chat);
        var lines = store.Load();
        change(lines);
        store.Save(lines);
        if (capture)
            d.Sync.Capture();
        else
            LateWriter.Settle(d.Chat);
    }

    private static ChatHistory.Line Pick(List<ChatHistory.Line> lines, Random random) => lines[^random.Next(1, Math.Min(lines.Count, 15) + 1)];

    private static void Todos(Device d, Action<List<TodoStore.Todo>> change)
    {
        var file = d.PathOf(DayDoc);
        var day = JsonFiles.Read<TodoStore.Day>(file) ?? new TodoStore.Day { Date = "2027-01-02" };
        change(day.Todos);
        if (day.Todos.Count > 0)
            JsonFiles.Write(file, day);
        else
            File.Delete(file);
    }

    /// <summary>이 기기만의 칸을 빼고 파일이 다 같은지</summary>
    private static void Same(Device[] devices, string what)
    {
        Dictionary<string, JsonNode?> Read(Device d) => Directory.EnumerateFiles(d.Root, "*.json", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(d.Root, f), f => Strip(JsonNode.Parse(File.ReadAllText(f))));
        var first = Read(devices[0]);
        foreach (var d in devices.Skip(1))
        {
            var other = Read(d);
            Check(first.Keys.Order().SequenceEqual(other.Keys.Order()), what + ": 파일이 다름 " + string.Join(", ", first.Keys.Except(other.Keys).Union(other.Keys.Except(first.Keys))));
            foreach (var (name, node) in first)
                Check(JsonNode.DeepEquals(node, other[name]), $"{what}: {name} 이 다름");
        }
    }

    /// <summary>빈 칸은 없는 칸과 같다</summary>
    private static JsonNode? Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var name in o.Where(p => p.Value == null || p.Key is "focusAt" or "watchFile" or "watchSeen" or "watchAsked").Select(p => p.Key).ToList())
                    o.Remove(name);
                foreach (var (_, value) in o)
                    Strip(value);
                break;
            case JsonArray a:
                foreach (var value in a)
                    Strip(value);
                break;
        }
        return node;
    }
}
