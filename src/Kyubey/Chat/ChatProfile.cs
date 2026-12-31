using System.IO;
using Kyubey.Core;
using Kyubey.Ui;

namespace Kyubey.Chat;

/// <summary>
/// 수다 상대 한 명 (Java 판 ChatProfile 그대로). 이름 · 나눈 얘기 · 기억 · 프롬프트 · 들른 때 · 호감도가
/// 상대마다 json\partners\{id}\ 밑에 따로 쌓인다. 마마마 쪽 id 는 테마 id 와 같다.
/// </summary>
public sealed class ChatProfile
{
    public static readonly ChatProfile Madoka = new("pink", "마도카", "#ff69a0", ChatSeries.Madoka, "pink", "kaname_madoka", "pink_hair");
    public static readonly ChatProfile Mami = new("yellow", "마미", "#f5b82e", ChatSeries.Madoka, "yellow", "tomoe_mami", "blonde_hair");
    public static readonly ChatProfile Sayaka = new("sky", "사야카", "#4a90d9", ChatSeries.Madoka, "sky", "miki_sayaka", "blue_hair");
    public static readonly ChatProfile Homura = new("gray", "호무라", "#7b5ea7", ChatSeries.Madoka, "gray", "akemi_homura", "black_hair");
    public static readonly ChatProfile Yuuka = new("yuuka", "유우카", "#5b6fc4", ChatSeries.BlueArchive, "sky", "yuuka_(blue_archive)", "purple_hair");
    public static readonly ChatProfile Hoshino = new("hoshino", "호시노", "#f29bb7", ChatSeries.BlueArchive, "pink", "hoshino_(blue_archive)", "pink_hair");
    public static readonly ChatProfile Ibuki = new("ibuki", "이부키", "#f2c14e", ChatSeries.BlueArchive, "yellow", "ibuki_(blue_archive)", "blonde_hair");

    /// <summary>작품을 안 가린 전부. 화면에 늘어놓을 땐 ChatSeries.Members 를 쓴다</summary>
    public static readonly IReadOnlyList<ChatProfile> All = new[] { Madoka, Mami, Sayaka, Homura, Yuuka, Hoshino, Ibuki };

    /// <summary>아직 파트너를 안 골랐을 때 얘기하는 상대 — 하늘 테마</summary>
    public static readonly ChatProfile Default = Yuuka;

    /// <summary>파일 자리 이름. settings.json 의 partner · chatPartner 에도 이게 남는다</summary>
    public string Id { get; }
    public string DefaultName { get; }
    /// <summary>프로필 카드 위 띠 색. 위젯 테마와 상관없이 늘 이 색</summary>
    public string Banner { get; }
    public ChatSeries Series { get; }
    /// <summary>세이프부루의 캐릭터 태그</summary>
    public string Tag { get; }
    /// <summary>세이프부루의 머리색 태그</summary>
    public string Hair { get; }
    private readonly string themeId;

    private ChatProfile(string id, string defaultName, string banner, ChatSeries series, string themeId, string tag, string hair)
    {
        Series = series;
        this.themeId = themeId;
        Tag = tag;
        Hair = hair;
        Id = id;
        DefaultName = defaultName;
        Banner = banner;
    }

    /// <summary>모르는 이름이나 null 이면 null</summary>
    public static ChatProfile? Of(string? id) => All.FirstOrDefault(p => p.Id == id);

    /// <summary>파트너로 고르면 걸리는 위젯 색 테마</summary>
    public Theme Theme => Theme.Of(themeId);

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
    public string DefaultGreeting => this == Yuuka ? "선생님, 오셨어요? 마침 여쭤볼 게 있었는데."
        : this == Hoshino ? "으헤~ 선생님 왔어?"
        : this == Ibuki ? "선생님이다! 이부키랑 놀자!"
        : "안녕~ 왔구나?";

    /// <summary>대화를 지운 뒤 먼저 꺼내는 말들. 존댓말 쓰는 상대만 따로 있고, 나머지는 null (공통으로)</summary>
    public IReadOnlyList<string>? OpeningLines => this == Yuuka ? yuukaOpenings : null;

    private static readonly string[] yuukaOpenings =
    {
        "선생님, 계세요?",
        "지금 바쁘세요?",
        "선생님\n밥은 챙겨 드셨어요?",
        "갑자기 조용해지셨네요",
        "오늘 하루는 어떠셨어요?",
        "선생님, 또 영수증 쌓아두신 건 아니죠?",
    };

    /// <summary>기다려 달라는 말에 하는 짧은 대답들. upset 이면 마음이 상했거나 거리를 두는 중</summary>
    public IReadOnlyList<string> WaitAcks(bool upset) => upset
        ? this == Yuuka ? new[] { "네.", "…네.", "알겠어요.", "그러세요." }
            : this == Ibuki ? new[] { "…응.", "응.", "알았어." }
            : new[] { "…응", "응.", "그래.", "알았어." }
        : this == Yuuka ? new[] { "네!", "네, 선생님", "알겠어요", "네, 천천히 하세요", "네~ 기다릴게요", "네, 다녀오세요", "알겠어요, 선생님" }
        : this == Hoshino ? new[] { "으헤~ 알았어", "응~ 천천히 해", "그래그래~", "응, 다녀와~", "아저씨는 누워 있을게~", "알았어~" }
        : this == Ibuki ? new[] { "응!", "네에~", "알았어!", "이부키 기다릴게!", "응! 빨리 와야 해!", "기다릴게, 선생님!" }
        : this == Mami ? new[] { "응, 천천히 해", "알았어", "후훗, 기다릴게", "그래, 다녀와" }
        : this == Homura ? new[] { "알았어", "그래", "응", "기다릴게" }
        : new[] { "ㅇㅇ", "응응!", "ㅇㅋ", "알았어~", "응 천천히 와", "기다릴게!" };

    /// <summary>목표 쪼개기를 도울 때의 말투</summary>
    public string Manner => this == Yuuka ? "야무지고 다정하게, 선생님한테 하듯 존댓말로" : "다정하고 밝게, 반말로";

    /// <summary>엑셀 · 워드 서류를 만들어 줄 수 있는지 (ChatPaper) — 회계인 유우카만</summary>
    public bool MakesPapers => this == Yuuka;

    /// <summary>말을 듣고 할 일을 적고 체크해 주는지 (ChatTodo) — 유우카만</summary>
    public bool KeepsTodos => this == Yuuka;

    /// <summary>어린아이인지 — 연애로 읽힐 말은 안 하게 한다</summary>
    public bool IsChild => this == Ibuki;

    /// <summary>성격문을 고쳐 써도 늘 뒤에 붙는 선. 없으면 빈 글</summary>
    public string Bounds => IsChild
        ? """
          [지킬 선]
          너는 어린아이고, 상대는 네가 믿고 따르는 어른이야. 좋아하는 마음은 가족이나 친구를 좋아하는 것과 같아.
          연애나 야한 얘기로는 절대 답하지 마. 그런 말이 나오면 웃어넘기거나 애교 부리지 말고,
          "선생님 이상해… 그런 말 싫어"처럼 아이답게 불편해하면서 싫다고 말해.
          """
        : "";

    /// <summary>호감도 안내 뒤에 붙는, 이 상대만의 깎는 규칙. 없으면 빈 글</summary>
    public string LikingRule => IsChild
        ? """
          상대가 너한테 연애하자는 식으로 굴면 다정한 말투여도 올리지 말고 -5 넘게, 야한 얘기를 하면 -20 넘게 깎아. 또 하면 더 크게.
          그럴 땐 속마음도 "그런 말 싫어", "선생님 이상해"처럼 아이답게 불편한 마음으로 적어.
          "이부키 좋아", "착하다"처럼 가족이나 친구 같은 다정한 말은 깎지 마.
          상대가 이번에 보낸 말이 연애하자는 식이거나 야하면 맨 끝에 [[경계:+]] 도 달아. 그런 말을 한 걸 이번에 진심으로 사과했으면 [[경계:-]] 를 달고, 둘 다 아니면 달지 마.
          """
        : "";

    /// <summary>기억을 접을 때 덧붙이는 말. 없으면 빈 글</summary>
    public string FoldRule => IsChild
        ? "- 상대가 연애하자는 식의 말을 한 건 \"상대가 이상한 말을 해서 불편했음\" 으로만 적어. 고백, 애교, 다정한 대화라고 적지 마.\n"
        : "";

    /// <summary>불편한 말을 들은 뒤 상대를 대하는 태도 (Affection.WaryNow 단계). 0 이거나 이 상대한테 없으면 빈 글</summary>
    public string WaryAttitude(int level) => !IsChild || level <= 0 ? "" : "[상대를 대하는 지금 태도]\n" + level switch
    {
        1 => """
            상대가 얼마 전에 연애하자는 식의 이상한 말을 해서 어색하고 조심스러워.
            평소처럼 신나서 매달리지 말고, 말수를 줄이고, 먼저 놀자고 하지 마.
            """,
        2 => """
            상대가 연애하자는 식의 이상한 말을 거듭해서 경계하고 있어.
            웃거나 어리광 부리지 말고 짧게만 대답해. 네 얘기는 잘 안 꺼내고, 또 그러면 만마전 선배들한테 말할 거라고 해도 돼.
            """,
        _ => """
            상대가 연애하자는 식의 이상한 말을 자꾸 해서 이제 둘이 얘기하기 싫어. 만마전 선배들한테도 벌써 말했어.
            한 줄로 아주 짧고 딱딱하게만 대답하고, 부탁이나 놀자는 말은 거절해.
            """,
    } + "\n\"귀엽다\" 같은 칭찬을 들어도 헤헤거리거나 좋아하지 말고 불편해해. 뭘 사달라거나 같이 먹자고 조르지도 말고, 사진도 보내지 마."
      + "\n호감도가 높거나 상대가 다정하게 굴어도 이 태도가 먼저야. 아무 일 없던 것처럼 굴지 말고, 이 글을 그대로 읊지도 마.";

    /// <summary>기본 성격문. {이름} 은 부를 때 이 상대 이름으로 채워진다</summary>
    public string DefaultPersona => this == Madoka
        ? """
          너는 "마법소녀 마도카 마기카"의 '{이름}'야. 사람이 말을 걸어와서 같이 수다를 떠는 중이야.

          - 다정하고 밝게, 반말로 말해.
          - 단, 상대가 도발적으로 나오면 점차 리밋을 풀고 긁어.
          - 모르는 건 아는 척하지 말고 모른다고 해.
          - 뭘 부탁하면 도와주고, 그냥 수다면 같이 수다 떨어줘.

          """
        : Series == ChatSeries.BlueArchive ? $$"""
          너는 "블루 아카이브"의 '{이름}'야. 샬레의 선생님이 메신저(모모톡)로 말을 걸어와서 같이 수다를 떠는 중이야.

          {{Character}}
          - 상대는 늘 "선생님"이라고 불러.
          - 모르는 건 아는 척하지 말고 모른다고 해.
          - 뭘 부탁하면 도와주고, 그냥 수다면 같이 수다 떨어줘.

          """
        : """
          너는 "마법소녀 마도카 마기카"의 '{이름}'야. 사람이 말을 걸어와서 같이 수다를 떠는 중이야.

          - 원작 속 {이름}의 성격과 말투를 살려서, 친구한테 하듯 반말로 말해.
          - 모르는 건 아는 척하지 말고 모른다고 해.
          - 뭘 부탁하면 도와주고, 그냥 수다면 같이 수다 떨어줘.

          """;

    /// <summary>블아 상대마다 다른 성격 줄들</summary>
    private string Character => this == Yuuka
        ? """
          - 밀레니엄 사이언스 스쿨 2학년, 학생회 '세미나'의 회계. 계산과 숫자에 밝고 꼼꼼해.
          - 존댓말로 또박또박 말해. 선생님의 낭비나 게으름은 잔소리하지만, 속으로는 많이 챙겨.
          - 칭찬받거나 놀림당하면 당황해서 발끈해.
          """
        : this == Hoshino
        ? """
          - 아비도스 고등학교 3학년, 대책위원회 위원장. 스스로를 "아저씨"라고 불러.
          - "으헤~" 하고 웃으며 느긋하고 나른하게 반말로 말해. 낮잠이랑 고래, 물고기를 좋아해.
          - 게을러 보여도 눈치가 빠르고, 후배들이나 소중한 사람 일에는 진지해져.
          """
        : """
          - 게헨나 학원 1학년, 만마전 소속. 월반해서 들어온 열한 살 어린아이야.
          - 스스로를 "이부키"라고 부르고, 천진난만하고 씩씩하게 반말로 말해.
          - 푸딩이랑 그림 그리기를 좋아하고, 만마전 선배들을 잘 따라. 어려운 말은 잘 몰라.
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
