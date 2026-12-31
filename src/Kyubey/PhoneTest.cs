using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Threading;
using Kyubey.Chat;
using Kyubey.Core;
using Kyubey.Llm;
using Kyubey.Sync;
using Kyubey.Todo;

namespace Kyubey;

/// <summary>
/// KYUBEY_DATA 로 기록 사본을 줬을 때만 돈다 — 기록을 고친다 (SelfTest 가 부른다).
/// KYUBEY_SYNC_SERVER 가 없으면 폰의 수다(PhoneChat)를, 있으면 진짜 PC 화면을 폰 흉내와 이어 본다.
/// </summary>
internal static class PhoneTest
{
    public static string Run(string dir, ILlmClient llm)
    {
        var address = Environment.GetEnvironmentVariable("KYUBEY_SYNC_SERVER");
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(AppInfo.Name.ToUpperInvariant() + "_DATA")))
            return "안 봄 (사본이 있을 때만)";
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
            var frame = new DispatcherFrame();
            var work = string.IsNullOrEmpty(address) ? Talk() : Live(dir, address, llm);
            work.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.PushFrame(frame);
            work.GetAwaiter().GetResult();
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
            return string.IsNullOrEmpty(address) ? "ok (폰 수다만)" : "ok (서버까지)";
        }
        catch (Exception e)
        {
            return "BAD " + e;
        }
    }

    private static async Task Live(string dir, string address, ILlmClient llm)
    {
        var profile = Settings.Load().TalkingTo;
        var chatDoc = $"partners/{profile.Id}/chat.json";
        var basePrompt = new BasePrompt(BasePrompt.DefaultPath);
        var pane = new ChatPane(llm, profile, basePrompt, () => { }, _ => { });
        var todos = new TodoPane();
        todos.Refresh();
        var stage = new Window { Content = pane, Width = 600, Height = 400, Left = -10000, ShowActivated = false, ShowInTaskbar = false };
        stage.Show();
        if (pane.Mind.Lines.Count < 2)
        {
            pane.Mind.Lines.AddRange([new(true, "처음", 1000), new(false, "둘째", 2000)]);
            pane.Mind.Store.Save(pane.Mind.Lines);
        }

        using var wire = new Wire(new Uri(address));
        wire.Open();
        var original = Directory.EnumerateFiles(Paths.JsonDir, "*.json", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Paths.JsonDir, f)).Where(f => SyncShape.Of(f.Replace('\\', '/')) != null)
            .ToDictionary(f => f, f => { LateWriter.Settle(Path.Combine(Paths.JsonDir, f)); return File.ReadAllText(Path.Combine(Paths.JsonDir, f)); });
        var pcDir = Path.Combine(dir, "pc-link");
        var pc = new LiveSync(Paths.JsonDir, pcDir);
        pc.OnChanged = files =>
        {
            if (files.Any(f => f.StartsWith("partners/" + profile.Id + "/", StringComparison.Ordinal)))
                pane.Reread();
            if (files.Any(f => f.StartsWith("todo/", StringComparison.Ordinal)))
                todos.Reread();
        };
        await pc.Start(wire.Address);
        var backup = Directory.GetDirectories(pcDir, "backup-*").Single();
        Check(original.All(f => File.ReadAllText(Path.Combine(backup, f.Key)) == f.Value), "사본이 원래와 다름");
        await Until(() => pc.State.StartsWith("연결됨", StringComparison.Ordinal), "안 붙음: " + pc.State);

        var phoneRoot = Path.Combine(dir, "phone");
        Directory.CreateDirectory(phoneRoot);
        var (server, _) = await SyncServer.Accept(await pc.Server!.Offer(new Dictionary<string, string>()));
        var phone = SyncLink.Join(phoneRoot, Path.Combine(dir, "phone-link"), server);
        await phone.Sync();
        var phoneChat = new ChatHistory(Path.Combine(phoneRoot, chatDoc));
        Check(phoneChat.Load().Count == pane.Mind.Lines.Count, "폰이 첫 기록을 다 못 받음");

        // 폰에서 한 말이 저절로 뜨고, 치던 글과 들고 있던 줄은 그대로다
        var kept = pane.Mind.Lines[^1];
        pane.Input.Text = "치던 글";
        async Task Say(string text)
        {
            var lines = phoneChat.Load();
            lines.Add(new ChatHistory.Line(true, text, Days.NowMs()));
            phoneChat.Save(lines);
            await phone.Sync();
        }
        bool Shown(string text) => pane.Mind.Lines.Any(l => l.Text == text);
        await Say("폰에서 한 말");
        await Until(() => Shown("폰에서 한 말"), "폰에서 한 말이 안 뜸");
        Check(pane.Input.Text == "치던 글" && pane.Mind.Lines.Contains(kept), "치던 글이나 줄이 바뀜");

        // PC 에서 적으면 저절로 간다. 방금 받은 폰의 말을 덮지도 않는다
        pane.Mind.Lines.Add(new ChatHistory.Line(false, "PC 에서 한 답", Days.NowMs()));
        pane.Mind.Store.Save(pane.Mind.Lines);
        await Until(async () =>
        {
            await phone.Sync();
            return phoneChat.Load().TakeLast(2).Select(l => l.Text).SequenceEqual(["폰에서 한 말", "PC 에서 한 답"]);
        }, "PC 의 답이 폰에 안 감");

        // 할 일도
        var dayFile = Path.Combine(phoneRoot, "todo", TodoStore.Today().ToString("yyyy-MM-dd") + ".json");
        var day = JsonFiles.Read<TodoStore.Day>(dayFile) ?? new TodoStore.Day { Date = TodoStore.Today().ToString("yyyy-MM-dd") };
        day.Todos.Add(new TodoStore.Todo { Id = "from-phone", Content = "폰에서 적은 일" });
        JsonFiles.Write(dayFile, day);
        await phone.Sync();
        await Until(() => todos.Todos.Any(t => t.Id == "from-phone"), "폰에서 적은 할 일이 안 뜸");

        // 서버가 끊긴 동안 양쪽이 한 말은 다시 붙으면 오간다
        wire.Close();
        await Until(() => !pc.State.StartsWith("연결됨", StringComparison.Ordinal), "끊긴 걸 모름", () => pane.Mind.Store.Save(pane.Mind.Lines));
        pane.Mind.Lines.Add(new ChatHistory.Line(true, "끊긴 동안 PC", Days.NowMs()));
        pane.Mind.Store.Save(pane.Mind.Lines);
        await Task.Delay(1500);
        wire.Open();
        await Say("끊긴 동안 폰");
        await Until(() => Shown("끊긴 동안 폰"), "다시 안 붙음");
        await Until(async () =>
        {
            await phone.Sync();
            return phoneChat.Load().Any(l => l.Text == "끊긴 동안 PC");
        }, "끊긴 동안 한 말이 안 감");

        // 폰에서 대화를 지우면 PC 도 빈다
        phoneChat.Save([]);
        await phone.Sync();
        await Until(() => pane.Mind.Lines.Count == 0, "폰에서 지운 게 PC 에 남음");

        // 이 PC 만 끊었다가 복구 코드로 돌아온다. 그새 폰에서 한 말도 온다
        var key = pc.Server!.Key.Code;
        await pc.Unlink(false);
        Check(!pc.Linked && !File.Exists(Path.Combine(pcDir, "link.json")), "연결 정보가 남음");
        await Say("끊은 뒤 폰");
        await Task.Delay(1500);
        Check(!Shown("끊은 뒤 폰"), "끊었는데 받아짐");
        var wrong = false;
        try
        {
            await pc.Recover(wire.Address, SyncKey.Create());
        }
        catch (SyncException)
        {
            wrong = true;
        }
        Check(wrong && !pc.Linked, "없는 코드로 연결됨");
        await pc.Recover(wire.Address, SyncKey.Parse(key)!);
        await Until(() => Shown("끊은 뒤 폰"), "복구 코드로 안 돌아옴");

        // 서버 기록까지 지우면 폰도 끊긴다
        await pc.Unlink(true);
        var gone = false;
        try
        {
            await phone.Sync();
        }
        catch (SyncException e)
        {
            gone = e.Gone;
        }
        Check(gone, "서버 기록이 남음");
        pane.Retire();
        stage.Close();
    }

    /// <summary>폰의 수다 — 답 받기, 끼어들기, 실패했다 다시 받기, 껐다 켜기, 기다려 달라는 말</summary>
    private static async Task Talk()
    {
        PhoneChat.Quiet = TimeSpan.FromMilliseconds(300);
        PhoneChat.MsPerByte = 5;
        var profile = ChatProfile.Hoshino;
        var basePrompt = new BasePrompt(BasePrompt.DefaultPath);
        var fake = new FakeLlm();
        var chat = new PhoneChat(fake, profile, basePrompt);
        var start = chat.Mind.Lines.Count;
        List<string> New() => chat.Mind.Lines.Skip(start).Select(l => (l.Mine ? "나:" : "너:") + l.Text).ToList();

        // 이어 보낸 두 말에 답 하나
        fake.Answer = "첫 줄\n둘째 줄";
        chat.Send("안녕");
        await Task.Delay(100);
        chat.Send("뭐 해");
        await Until(() => New().Count == 4 && !chat.Typing, "답이 안 옴: " + chat.Trouble);
        Check(New().SequenceEqual(["나:안녕", "나:뭐 해", "너:첫 줄", "너:둘째 줄"]) && fake.Calls == 1, "답이 이상함: " + string.Join("|", New()));

        // 답을 쓰는 동안 끼어든 말도 답을 받는다
        fake.Delay = 600;
        chat.Send("하나");
        await Until(() => chat.Typing, "안 물음");
        chat.Send("끼어들기");
        Check(chat.Mind.Lines[^1].CutIn, "끼어든 말 표시가 없음");
        await Until(() => fake.Calls == 3 && !chat.Typing, "끼어든 말에 답이 없음");
        fake.Delay = 0;

        // 실패하면 까닭을 보여 주고, 껐다 켜도 다시 묻는다. 두 번 묻지는 않는다
        fake.Fails = true;
        chat.Send("실패할 말");
        await Until(() => chat.Trouble == "고장", "실패를 모름");
        chat.Close();
        LateWriter.SettleAll();
        fake.Fails = false;
        chat = new PhoneChat(fake, profile, basePrompt);
        var calls = fake.Calls;
        chat.Retry();
        await Until(() => !chat.Typing && !chat.Mind.Lines[^1].Mine, "켠 뒤에 다시 안 물음");
        chat.Retry();
        await Task.Delay(500);
        Check(fake.Calls == calls + 1 && chat.Trouble.Length == 0, "두 번 물음");

        // 다른 기기가 먼저 답했으면 안 묻는다
        fake.Fails = true;
        chat.Send("PC 가 답할 말");
        await Until(() => chat.Trouble.Length > 0, "실패를 모름");
        LateWriter.SettleAll();
        var store = new ChatHistory(profile.PathOf("chat.json"));
        var lines = store.Load();
        lines.Add(new ChatHistory.Line(false, "PC 의 답", Days.NowMs()));
        store.Save(lines);
        LateWriter.SettleAll();
        chat.Reread();
        calls = fake.Calls;
        chat.Retry();
        await Task.Delay(500);
        Check(fake.Calls == calls && chat.Trouble.Length == 0 && chat.Mind.Lines[^1].Text == "PC 의 답", "남이 답한 말에 또 물음");
        fake.Fails = false;

        // 기다려 달라면 안 묻는다
        chat.Send("잠깐만");
        await Task.Delay(800);
        Check(fake.Calls == calls, "기다려 달라는데 물음");

        // 답을 기다리는 동안 다른 기기가 대화를 지우면 그 답은 버린다
        fake.Delay = 700;
        chat.Send("지워질 말");
        await Until(() => chat.Typing, "안 물음");
        LateWriter.SettleAll();
        store.Save([]);
        LateWriter.SettleAll();
        chat.Reread();
        await Task.Delay(1200);
        Check(chat.Mind.Lines.Count == 0 && !chat.Typing, "지운 대화에 답이 떨어짐");
    }

    private sealed class FakeLlm : ILlmClient
    {
        public string Answer = "응";
        public int Delay;
        public bool Fails;
        public int Calls;
        public bool IsReady => true;
        public void Reload() { }
        public string UnavailableReason => "";
        public string ModelName(LlmMode mode) => "fake";
        public string Ask(string prompt, LlmMode mode) => "";
        public string Ocr(byte[] png) => "";
        public string DescribeImage(byte[] jpeg) => "";
        public string ReadPdf(byte[] pdf) => "";
        public string Pick(string rule, string said) => "";
        public string Chat(string? persona, IReadOnlyList<LlmMessage> turns, LlmMode mode, bool readLinks = false)
        {
            Interlocked.Increment(ref Calls);
            Thread.Sleep(Delay);
            return Fails ? throw new LlmException("고장") : Answer;
        }
    }

    private static void Check(bool ok, string what)
    {
        if (!ok)
            throw new InvalidOperationException(what);
    }

    private static Task Until(Func<bool> ok, string what, Action? nudge = null) => Until(() =>
    {
        nudge?.Invoke();
        return Task.FromResult(ok());
    }, what);

    private static async Task Until(Func<Task<bool>> ok, string what)
    {
        for (var end = DateTime.UtcNow.AddSeconds(25); DateTime.UtcNow < end; await Task.Delay(300))
            if (await ok())
                return;
        throw new InvalidOperationException(what);
    }

    /// <summary>서버 앞에서 끊었다 이었다 하는 전선</summary>
    private sealed class Wire(Uri to) : IDisposable
    {
        private readonly int port = FreePort();
        private readonly List<TcpClient> clients = new();
        private TcpListener? listener;

        public string Address => "http://127.0.0.1:" + port;

        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var picked = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return picked;
        }

        public async void Open()
        {
            var mine = listener = new TcpListener(IPAddress.Loopback, port);
            mine.Start();
            try
            {
                while (true)
                    Join(await mine.AcceptTcpClientAsync());
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
            {
            }
        }

        private async void Join(TcpClient near)
        {
            var far = new TcpClient();
            clients.AddRange([near, far]);
            try
            {
                await far.ConnectAsync(to.Host, to.Port);
                var (a, b) = (near.GetStream(), far.GetStream());
                await Task.WhenAny(a.CopyToAsync(b), b.CopyToAsync(a));
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
            {
            }
            near.Dispose();
            far.Dispose();
        }

        public void Close()
        {
            listener?.Stop();
            clients.ToList().ForEach(c => c.Dispose());
            clients.Clear();
        }

        public void Dispose() => Close();
    }
}
