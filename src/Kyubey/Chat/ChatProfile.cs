using System.IO;
using Kyubey.Core;
using Kyubey.Ui;

namespace Kyubey.Chat;

/// <summary>
/// 수다 상대 한 명 (Java 판 ChatProfile 그대로). 이름 · 나눈 얘기 · 기억 · 프롬프트 · 들른 때 · 호감도가
/// 상대마다 json\partners\{id}\ 밑에 따로 쌓인다. id 는 테마 id 와 같다.
/// </summary>
public sealed class ChatProfile
{
    public static readonly ChatProfile Madoka = new("pink", "마도카", "#ff69a0");
    public static readonly ChatProfile Mami = new("yellow", "마미", "#f5b82e");
    public static readonly ChatProfile Sayaka = new("sky", "사야카", "#4a90d9");
    public static readonly ChatProfile Homura = new("gray", "호무라", "#7b5ea7");

    public static readonly IReadOnlyList<ChatProfile> All = new[] { Madoka, Mami, Sayaka, Homura };

    /// <summary>아직 파트너를 안 골랐을 때 얘기하는 상대 — 회색 테마</summary>
    public static readonly ChatProfile Default = Homura;

    /// <summary>파일 자리 이름 (테마 id 와 같다). settings.json 의 partner · chatPartner 에도 이게 남는다</summary>
    public string Id { get; }
    public string DefaultName { get; }
    /// <summary>프로필 카드 위 띠 색. 위젯 테마와 상관없이 늘 이 색</summary>
    public string Banner { get; }

    private ChatProfile(string id, string defaultName, string banner)
    {
        Id = id;
        DefaultName = defaultName;
        Banner = banner;
    }

    /// <summary>모르는 이름이나 null 이면 null</summary>
    public static ChatProfile? Of(string? id) => All.FirstOrDefault(p => p.Id == id);

    /// <summary>파트너로 고르면 걸리는 위젯 색 테마</summary>
    public Theme Theme => Theme.Of(Id);

    /// <summary>파트너를 따로 고르기 전의 settings.json 을 읽을 때만 — 그땐 테마가 상대를 정했다</summary>
    public static ChatProfile ForTheme(Theme theme, string? pastelPick) => theme.Id switch
    {
        "pink" => Madoka,
        "yellow" => Mami,
        "sky" => Sayaka,
        "gray" or "gray-gradient" => Homura,
        _ => Of(pastelPick) ?? Madoka,
    };

    /// <summary>이 상대의 파일 하나가 놓일 자리 (name 은 "chat.json" 처럼)</summary>
    public string PathOf(string name) => Path.Combine(Paths.JsonDir, "partners", Id, name);

    public const string ArchiveDir = "chats_old";

    private static readonly Dictionary<string, string> madokaOldFiles = new()
    {
        ["chat.json"] = "chat.json", ["chats"] = ArchiveDir, ["memo.json"] = "memo.json",
        ["prompt.json"] = "prompt.json", ["presence.json"] = "presence.json", ["affection.json"] = "affection.json",
    };

    /// <summary>예전 자리에 있는 파일을 지금 자리로 옮긴다. 새 자리에 벌써 있으면 안 건드린다</summary>
    public static void MoveOldFiles()
    {
        foreach (var (old, now) in madokaOldFiles)
            Move(Paths.Json(old), Madoka.PathOf(now));
        foreach (var p in All)
            Move(p.PathOf("chats"), p.PathOf(ArchiveDir));
    }

    private static void Move(string old, string moved)
    {
        var exists = File.Exists(old) || Directory.Exists(old);
        if (!exists || File.Exists(moved) || Directory.Exists(moved))
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
            if (Directory.Exists(old))
                Directory.Move(old, moved);
            else
                File.Move(old, moved);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>대화가 빈 상대를 처음 열 때 하는 기본 첫마디</summary>
    public string DefaultGreeting => "안녕~ 왔구나?";

    /// <summary>기본 성격문. {이름} 은 부를 때 이 상대 이름으로 채워진다</summary>
    public string DefaultPersona => this == Madoka
        ? """
          너는 "마법소녀 마도카 마기카"의 '{이름}'야. 사람이 말을 걸어와서 같이 수다를 떠는 중이야.

          - 다정하고 밝게, 반말로 말해.
          - 단, 상대가 도발적으로 나오면 점차 리밋을 풀고 긁어.
          - 모르는 건 아는 척하지 말고 모른다고 해.
          - 뭘 부탁하면 도와주고, 그냥 수다면 같이 수다 떨어줘.

          """
        : """
          너는 "마법소녀 마도카 마기카"의 '{이름}'야. 사람이 말을 걸어와서 같이 수다를 떠는 중이야.

          - 원작 속 {이름}의 성격과 말투를 살려서, 친구한테 하듯 반말로 말해.
          - 모르는 건 아는 척하지 말고 모른다고 해.
          - 뭘 부탁하면 도와주고, 그냥 수다면 같이 수다 떨어줘.

          """;

    /// <summary>지금 이 상대한테 붙은 이름 — 프롬프트 창에서 고쳐 둔 게 있으면 그것</summary>
    public string DisplayName
    {
        get
        {
            var custom = new ChatPrompt(PathOf("prompt.json")).PeekName();
            return string.IsNullOrWhiteSpace(custom) ? DefaultName : custom;
        }
    }

    public override string ToString() => Id;
}
