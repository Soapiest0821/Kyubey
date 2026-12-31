using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kyubey.Sync;

/// <summary>
/// 이 기기가 든 묶음 하나 — 서버 주소 · 열쇠 · 어디까지 받았는지를 link.json 에 들고, Sync 로 보내고 받는다.
/// 다 한 스레드(화면)에서 부를 것. 네트워크를 기다리는 동안만 자리를 비우고, 파일을 건드리는 일은 그 스레드에서 한다.
/// </summary>
public sealed class SyncLink
{
    private const string LinkFile = "link.json";
    private const string StateFile = "state.json";

    private sealed class Saved
    {
        [JsonPropertyName("server")] public string Server { get; set; } = "";
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        /// <summary>서버의 몇 번까지 받았는지</summary>
        [JsonPropertyName("upto")] public long Upto { get; set; }
        /// <summary>첫 기록을 다 받기 전이면 true — 그동안은 이 기기 것을 안 보낸다</summary>
        [JsonPropertyName("joining")] public bool Joining { get; set; }
    }

    private readonly string dir;
    private readonly Saved saved;
    private readonly SyncFolder folder;
    private bool busy;
    private bool again;

    public SyncServer Server { get; }

    /// <summary>파일이 바뀌었다 (기록 폴더 기준 이름들). 돌아가기 전에 그 자리에서 다시 읽을 것 (SyncFolder)</summary>
    public Action<IReadOnlyList<string>> OnChanged { get; set; } = _ => { };

    private SyncLink(string root, string dir, Saved saved)
    {
        this.dir = dir;
        this.saved = saved;
        Server = new SyncServer(saved.Server, SyncKey.Parse(saved.Key) ?? throw new SyncException("연결 정보가 깨졌어. 기기를 다시 연결해 줘", true));
        folder = new SyncFolder(root, Path.Combine(dir, StateFile));
    }

    /// <summary>전에 연결해 둔 것. 없으면 null. root 는 기록 폴더, dir 은 연결 정보를 둘 자리 (기록 폴더 안이어도 되지만 저장소에 올라가면 안 된다 — 열쇠가 들어 있다)</summary>
    public static SyncLink? Load(string root, string dir)
    {
        var file = Path.Combine(dir, LinkFile);
        if (!File.Exists(file))
            return null;
        return new SyncLink(root, dir, JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) ?? throw new SyncException("연결 정보가 깨졌어. 기기를 다시 연결해 줘", true));
    }

    /// <summary>새 묶음을 만든다. 이 기기의 기록이 첫 기록이 된다</summary>
    public static async Task<SyncLink> Start(string root, string dir, string address, CancellationToken stop = default)
    {
        var server = new SyncServer(address, SyncKey.Create());
        await server.Create(stop);
        return Begin(root, dir, server, false);
    }

    /// <summary>
    /// 있는 묶음에 들어간다 (QR 이나 복구 코드로). 같은 파일이 있으면 묶음의 것으로 덮으니, 쓰던 기록이 있는 기기면
    /// 먼저 사본을 떠 둘 것
    /// </summary>
    public static SyncLink Join(string root, string dir, SyncServer server) => Begin(root, dir, server, true);

    private static SyncLink Begin(string root, string dir, SyncServer server, bool joining)
    {
        if (File.Exists(Path.Combine(dir, LinkFile)))
            throw new SyncException("이미 연결돼 있어");
        Directory.CreateDirectory(dir);
        // 지난 묶음에서 쓰던 상태가 남았으면 새 묶음에 하나도 안 보내게 된다
        File.Delete(Path.Combine(dir, StateFile));
        var link = new SyncLink(root, dir, new Saved { Server = server.Address, Key = server.Key.Code, Joining = joining });
        link.Save();
        return link;
    }

    /// <summary>이 기기만 묶음에서 나간다. 기록은 그대로 남는다</summary>
    public void Forget()
    {
        File.Delete(Path.Combine(dir, LinkFile));
        File.Delete(Path.Combine(dir, StateFile));
    }

    private void Save()
    {
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, LinkFile);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(saved));
        File.Move(file + ".tmp", file, true);
    }

    /// <summary>내 것을 보내고 남의 것을 받는다. 하는 중에 또 부르면 끝나고 한 번 더 한다. 안 되면 SyncException — 못 보낸 건 다음에 간다</summary>
    public async Task Sync(CancellationToken stop = default)
    {
        if (busy)
        {
            again = true;
            return;
        }
        busy = true;
        try
        {
            do
            {
                again = false;
                if (!saved.Joining)
                    await Push(stop);
                await Pull(stop);
            }
            while (again);
        }
        finally
        {
            busy = false;
        }
    }

    private async Task Push(CancellationToken stop)
    {
        folder.Capture();
        Tell(folder.TakeWritten());
        while (folder.Outgoing.Count > 0)
            folder.Sent(await Server.Push(folder.Outgoing.ToList(), stop));
    }

    private void Tell(List<string> files)
    {
        if (files.Count > 0)
            OnChanged(files);
    }

    private async Task Pull(CancellationToken stop)
    {
        for (var more = true; more;)
        {
            (var changes, var upto, more) = await Server.Pull(saved.Upto, stop);
            if (upto > saved.Upto)
            {
                var files = saved.Joining ? folder.Join(changes) : folder.Receive(changes);
                saved.Upto = upto;
                Save();
                Tell(files);
            }
        }
        if (!saved.Joining)
            return;
        saved.Joining = false;
        Save();
        again = true; // 묶음에 없던 이 기기 것을 이제 보낸다
    }
}
