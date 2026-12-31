namespace Kyubey.Search;

/// <summary>
/// 위젯 자체 명령어 (Java 판 kyubey.search.Builtin 그대로).
/// 이름은 하나가 아닐 수 있다 — 맨 앞이 대표 이름이고 뒤는 딴 이름. 목록엔 대표 이름만 뜬다.
/// 실제로 뭘 하는지는 MainWindow 가 맡는다.
/// </summary>
public sealed class Builtin
{
    public static readonly Builtin New = new("new", "새로 등록하기");
    public static readonly Builtin Edit = new("edit", "등록해둔 거 고치기");
    public static readonly Builtin Scan = new("scan", "설치된 앱 순회", "순회");
    public static readonly Builtin Settings = new("settings", "설정 (폴더 · 캐릭터 그림 · 할 일 색 · 투명도)", "설정", "setup");
    public static readonly Builtin Capture = new("캡쳐", "화면 잘라서 복사/검색 (Win+Alt+Z)", "캡처", "capture");
    public static readonly Builtin Restart = new("restart", Core.Paths.RepoRoot != null ? "새로 빌드해서 다시 켜기" : "다시 켜기", "ㄱㄷ");
    public static readonly Builtin Exit = new("exit", "위젯 끄기");
    public static readonly Builtin SendFile = new("파일 송신", "폰으로 파일 보내기 (QR)");
    public static readonly Builtin ReceiveFile = new("파일 수신", "폰에서 파일 받기 (QR → 다운로드 폴더)");
    public static readonly Builtin Phone = new("폰 연결", "폰에서도 이어서 수다 떨기 (QR)", "휴대폰 연결", "phone");
    /// <summary>되돌릴 수 없어서 이름을 통째로 쳐야 목록에 오른다 (Resolver.MatchBuiltins)</summary>
    public static readonly Builtin ClearChat = new("채팅 삭제", "채팅 상대랑 나눈 얘기 지우기", "대화 삭제");
    public static readonly Builtin ChatPrompt = new("채팅 프롬프트", "채팅 상대 이름 · 성격(프롬프트) 고치기", "대화 프롬프트");
    public static readonly Builtin ResetLiking = new("호감도 초기화", "채팅 상대 호감도 0 으로 되돌리기");
    public static readonly Builtin Keys = new("keys", "Gemini 키 관리 (.env)", "key", "키");
    public static readonly Builtin Todo = new("todo", "할 일 (한 주 보기)", "투두", "할일", "새애");
    public static readonly Builtin Top = new("top", "많이 쓴 검색어 랭킹");
    public static readonly Builtin Patch = new("patch", "패치 노트");
    public static readonly Builtin Prompt = new("prompt", "채팅 상대 이름 · 시작 멘트 · 성격 고치기");
    /// <summary>지금 버전을 보고 새 버전을 바로 찾는다. 업데이트를 받는 판(AppInfo.Updates)에만 있다</summary>
    public static readonly Builtin Update = new("update", "버전 확인 · 업데이트");

    /// <summary>Java 판 enum 순서 그대로 — 목록에 뜨는 순서가 이걸 따른다</summary>
    public static readonly IReadOnlyList<Builtin> All = new[]
    {
        New, Edit, Scan, Settings, Capture, Restart, Exit, SendFile, ReceiveFile, Phone,
        ClearChat, ChatPrompt, ResetLiking, Keys, Todo, Top, Patch, Prompt, Update,
    }.Where(b => b != Update || AppInfo.Updates).ToArray();

    /// <summary>"/" 로 시작하게 쳤을 때 오르는 명령어들</summary>
    public static readonly IReadOnlyList<Builtin> Slash = new[] { Top, Patch, Prompt, Update, Todo, Keys, Settings, Restart }
        .Where(b => b != Update || AppInfo.Updates).ToArray();

    public string Keyword { get; }
    public string Label { get; }
    public IReadOnlyList<string> Keywords { get; }

    private Builtin(string keyword, string label, params string[] aliases)
    {
        Keyword = keyword;
        Label = label;
        Keywords = new[] { keyword }.Concat(aliases).ToArray();
    }

    /// <summary>슬래시로만 부르는 명령어 — 그냥 쳐선 목록에 안 오른다</summary>
    public bool SlashOnly => this == Top || this == Patch || this == Prompt || this == Update;

    public bool AnswersTo(string typed) => Keywords.Contains(typed);

    public bool StartsWith(string typed) => Keywords.Any(name => name.StartsWith(typed, StringComparison.Ordinal));

    public static Builtin? Of(string keyword) => All.FirstOrDefault(b => b.AnswersTo(keyword));

    public SearchResult AsResult() => new(Label, ResultType.Builtin, Keyword, null, Keyword);

    public SearchResult AsSlashResult() => new("/" + Keyword + "  " + Label, ResultType.Builtin, Keyword, null, "/" + Keyword);
}
