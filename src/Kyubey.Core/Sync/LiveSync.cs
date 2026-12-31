using Kyubey.Core;

namespace Kyubey.Sync;

/// <summary>
/// 켜져 있는 동안 다른 기기와 기록을 맞춘다 (PC 와 폰이 같이 쓴다). 내가 뭘 적으면 잠깐 모았다 보내고, 남이 적은 건 서버가 알려 주면 받는다.
/// 끊기면 쉬었다 다시 붙는다. 다 화면 스레드에서 만들고 부를 것.
/// </summary>
public sealed class LiveSync
{
    private static readonly TimeSpan Gather = TimeSpan.FromMilliseconds(700);
    private const int RetryMinSeconds = 3;
    private const int RetryMaxSeconds = 60;
    /// <summary>이만큼 붙어 있었으면 제대로 붙은 것 — 다시 붙을 때 처음부터 짧게 쉰다</summary>
    private static readonly TimeSpan Steady = TimeSpan.FromSeconds(30);

    private readonly string root;
    private readonly string dir;
    private readonly SynchronizationContext screen;
    private CancellationTokenSource? gathering;
    /// <summary>쉬거나 듣던 걸 그만두고 바로 다시 붙게 한다</summary>
    private CancellationTokenSource kick = new();
    private readonly HashSet<Task> running = new();
    private SyncLink? link;
    private CancellationTokenSource? stop;

    /// <summary>다른 기기에서 바뀐 파일들 (기록 폴더 기준). 그 자리에서 다시 읽을 것</summary>
    public Action<IReadOnlyList<string>> OnChanged { get; set; } = _ => { };
    /// <summary>State 가 바뀌었다</summary>
    public event Action? StateChanged;

    public bool Linked => link != null;
    /// <summary>지금 어떤지 한 줄 (설정 창에 뜬다)</summary>
    public string State { get; private set; } = "";
    /// <summary>새 기기를 들일 때 쓰는 서버와 열쇠. 연결 안 했으면 null</summary>
    public SyncServer? Server => link?.Server;

    /// <summary>동기화 서버 주소. 아직 없으면 null</summary>
    public static string? Address => Env.Get("SYNC_SERVER") ?? (AppInfo.SyncServer.Length > 0 ? AppInfo.SyncServer : null);

    /// <summary>연결 정보와 사본을 두는 자리. 열쇠가 들어 있어서 저장소에 안 올라가는 기록 폴더 안에 둔다</summary>
    public static string DefaultDir => Paths.Json("sync");

    public LiveSync(string root, string dir)
    {
        this.root = root;
        this.dir = dir;
        screen = SynchronizationContext.Current ?? throw new InvalidOperationException("화면 스레드에서 만들어야 한다");
        JsonFiles.Written += Noticed;
    }

    /// <summary>전에 연결해 뒀으면 이어서 돌린다</summary>
    public void Resume()
    {
        try
        {
            if (SyncLink.Load(root, dir) is { } saved)
                Run(saved);
        }
        catch (Exception e)
        {
            Say("연결 정보를 못 읽었어: " + e.Message);
        }
    }

    /// <summary>새 묶음을 만들어 이 PC 의 기록을 올린다. 먼저 사본을 떠 둔다</summary>
    public async Task Start(string address)
    {
        Backup();
        Run(await SyncLink.Start(root, dir, address));
    }

    /// <summary>복구 코드로 있던 묶음에 들어간다. 이 PC 의 같은 기록은 묶음의 것으로 덮이니 먼저 사본을 떠 둔다</summary>
    public async Task Recover(string address, SyncKey key)
    {
        var server = new SyncServer(address, key);
        await server.Pull(int.MaxValue); // 그런 묶음이 있는지부터 — 없으면 여기서 던진다
        Backup();
        Run(SyncLink.Join(root, dir, server));
    }

    /// <summary>QR 이 알려 준 묶음에 들어간다. 기록이 비어 있는 새 기기에서만 (아니면 Recover)</summary>
    public void Join(SyncServer server) => Run(SyncLink.Join(root, dir, server));

    /// <summary>끊긴 줄 모르고 있을 수 있으니 바로 다시 붙는다 — 폰이 뒤에 있다가 앞으로 나올 때</summary>
    public void Wake()
    {
        if (link == null)
            return;
        var old = kick;
        kick = new CancellationTokenSource();
        old.Cancel();
    }

    /// <summary>적어 둔 걸 지금 보낸다 — 앱이 뒤로 갈 때</summary>
    public void Flush()
    {
        LateWriter.SettleAll();
        gathering?.Cancel();
        if (link != null)
            Track(Once());
    }

    /// <summary>연결을 끊는다. everywhere 면 서버의 기록까지 지워 폰도 끊긴다. 이 PC 의 기록은 그대로 남는다</summary>
    public async Task Unlink(bool everywhere)
    {
        if (link is not { } old)
            return;
        if (everywhere)
        {
            try
            {
                await old.Server.Delete();
            }
            catch (SyncException e) when (e.Gone)
            {
                // 벌써 지워졌다
            }
        }
        // 하던 일이 끝난 뒤에 지워야 연결 정보가 되살아나지 않는다
        link = null;
        gathering?.Cancel();
        stop?.Cancel();
        await Task.WhenAll(running.ToList());
        old.Forget();
        Say("");
    }

    private void Run(SyncLink started)
    {
        link = started;
        stop = new CancellationTokenSource();
        started.OnChanged = files => OnChanged(files);
        Say("연결하는 중…");
        Track(Loop(started, stop.Token));
    }

    private async void Track(Task task)
    {
        running.Add(task);
        await task;
        running.Remove(task);
    }

    private async Task Loop(SyncLink mine, CancellationToken token)
    {
        var wait = RetryMinSeconds;
        while (!token.IsCancellationRequested)
        {
            var since = DateTime.UtcNow;
            using var either = CancellationTokenSource.CreateLinkedTokenSource(token, kick.Token);
            try
            {
                if (!await Once())
                    return;
                await mine.Server.Listen(() => Track(Once()), either.Token);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                System.Diagnostics.Debug.WriteLine("[sync] " + e.Message);
            }
            if (either.IsCancellationRequested)
            {
                wait = RetryMinSeconds;
                continue;
            }
            wait = DateTime.UtcNow - since > Steady ? RetryMinSeconds : Math.Min(wait * 2, RetryMaxSeconds);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(wait), either.Token);
            }
            catch (OperationCanceledException)
            {
                wait = RetryMinSeconds;
            }
        }
    }

    /// <summary>한 번 보내고 받는다. 묶음이 없어져 더 해 볼 것도 없으면 false</summary>
    private async Task<bool> Once()
    {
        if (link is not { } mine || stop is not { } source)
            return false;
        try
        {
            await mine.Sync(source.Token);
            if (link == mine)
                Say("연결됨 · " + DateTime.Now.ToString("HH:mm") + "에 맞춤");
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[sync] " + e);
            var gone = e is SyncException { Gone: true };
            if (link == mine)
                Say(gone ? "연결이 끊겼어. 끊고 다시 연결해 줘" : e.Message);
            return !gone;
        }
        return true;
    }

    /// <summary>기록이 하나 적혔다. 아무 스레드에서나 온다</summary>
    private void Noticed(string path) => screen.Post(_ =>
    {
        if (link == null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            || SyncShape.Of(Path.GetRelativePath(root, path).Replace('\\', '/')) == null)
            return;
        gathering?.Cancel();
        SendSoon(gathering = new CancellationTokenSource());
    }, null);

    private async void SendSoon(CancellationTokenSource mine)
    {
        try
        {
            await Task.Delay(Gather, mine.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (link != null)
            Track(Once());
    }

    /// <summary>맞추는 기록만 옆에 베껴 둔다</summary>
    private void Backup()
    {
        LateWriter.SettleAll();
        var to = Path.Combine(dir, "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        foreach (var file in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories).ToList())
        {
            var name = Path.GetRelativePath(root, file);
            if (SyncShape.Of(name.Replace('\\', '/')) == null)
                continue;
            var target = Path.Combine(to, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private void Say(string state)
    {
        State = state;
        StateChanged?.Invoke();
    }
}
