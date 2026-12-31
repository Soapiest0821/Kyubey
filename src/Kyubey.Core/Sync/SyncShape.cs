using System.Text.RegularExpressions;

namespace Kyubey.Sync;

/// <summary>파일 안의 목록 하나를 어떻게 줄로 나눌지</summary>
/// <param name="Name">목록이 든 칸. 파일 전체가 목록이면 ""</param>
/// <param name="Id">줄마다 하나뿐인 칸. null 이면 한 번 적고 안 고치는 줄이라 내용으로 가린다</param>
/// <param name="Max">이보다 많으면 앱이 오래된 것부터 버린다 — 그건 지운 게 아니다. 0 이면 안 버린다</param>
/// <param name="Ordered">차례를 사람이 정하는지. 아니면 생긴 순서</param>
public sealed record ListShape(string Name, string? Id, int Max = 0, bool Ordered = false);

/// <summary>맞출 파일 하나의 모양</summary>
public sealed record SyncShape
{
    /// <summary>덮어쓰지 않고 바뀐 만큼을 더하는 칸</summary>
    public string[] Sums { get; init; } = [];
    /// <summary>이 기기에만 뜻이 있어서 안 보내는 칸 (목록 줄에도 똑같이)</summary>
    public string[] Local { get; init; } = [];
    /// <summary>칸끼리 짝이 맞아야 해서 통째로 주고받는지</summary>
    public bool Whole { get; init; }
    /// <summary>파일이 없는 게 목록을 비웠다는 뜻인지. 아니면 없는 파일은 못 본 척한다 — 실수로 지운 게 딴 기기까지 번지지 않게</summary>
    public bool GoneIsEmpty { get; init; }
    public ListShape[] Lists { get; init; } = [];

    private static readonly SyncShape plain = new();
    private static readonly SyncShape whole = new() { Whole = true };
    private static readonly SyncShape chat = new() { Lists = [new("", "id", 300)] };
    private static readonly SyncShape affection = new() { Sums = ["value"], Lists = [new("history", null, 300), new("inners", null, 3)] };
    private static readonly SyncShape presence = new() { Local = ["focusAt"] };
    private static readonly SyncShape categories = new() { Lists = [new("", "id", Ordered: true)] };
    private static readonly SyncShape day = new()
    {
        Local = ["watchFile", "watchSeen", "watchAsked"], GoneIsEmpty = true, Lists = [new("todos", "id", Ordered: true)],
    };

    private static readonly Regex path = new(@"^(?:partners/[a-z0-9_-]+/(?<partner>chat|affection|memo|prompt|status|presence)|todo/(?<todo>categories|\d{4}-\d{2}-\d{2})|(?<base>prompt-base))\.json$");

    /// <summary>기록 폴더 기준 이름(/ 로 이은 것)의 모양. 맞추지 않는 파일이면 null — 받은 변경이 엉뚱한 파일을 못 건드리게 이름도 여기서 거른다</summary>
    public static SyncShape? Of(string doc)
    {
        var m = path.Match(doc);
        if (!m.Success)
            return null;
        if (m.Groups["base"].Success)
            return plain;
        if (m.Groups["todo"].Success)
            return m.Groups["todo"].Value == "categories" ? categories : day;
        return m.Groups["partner"].Value switch
        {
            "chat" => chat,
            "affection" => affection,
            "presence" => presence,
            "prompt" => plain,
            _ => whole, // memo · status
        };
    }
}
