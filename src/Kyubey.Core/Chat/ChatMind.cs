using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Kyubey.Core;
using Kyubey.Llm;
using Kyubey.Sync;

namespace Kyubey.Chat;

/// <summary>오늘 할 일 하나. Content 는 적은 글 그대로, Line 은 상대한테 보여줄 한 줄, Open 은 아직 안 끝낸 것, Note 는 고칠 때 알아야 할 것</summary>
public sealed record TodoLine(string Id, string Content, string Line, bool Open, string Note = "");

/// <summary>
/// 상대 한 명의 머릿속. 대화 · 기억 · 호감도 · 고쳐 쓴 안내문을 들고, 프롬프트를 짓고, 답에 숨은 표시를 풀고, 오래된 말을 메모로 접는다.
/// 언제 묻고 말풍선을 어떻게 뜸 들이며 올릴지는 모른다 — 그건 화면(PC 는 ChatPane)이 정한다. 답 하나는 Prepare → Ask → Read 로 받는다.
/// 모델한테는 최근 말풍선 WindowLines 개만 원문으로 주고, 그 앞은 WorkingMemory 에 접어둔 메모로 대신 들려준다.
///
/// 잠금이 없다. Ask · Fold.Ask 말고는 다 한 스레드(화면)에서 부를 것.
/// </summary>
public sealed partial class ChatMind
{
    private readonly ChatProfile profile;
    private readonly BasePrompt basePrompt;
    private readonly WorkingMemory memory;
    private readonly ChatPrompt prompt;
    private readonly List<ChatHistory.Line> lines;

    private string memo;
    /// <summary>여기까지 한 말은 메모에 접었다 (At)</summary>
    private long foldedUpTo;
    private int liking;
    private string customName;
    private string customPersona;
    private string customNudge;
    private string customTodo;
    private string customPraise;
    private string customGreeting;

    public ChatMind(ChatProfile profile, BasePrompt basePrompt)
    {
        this.profile = profile;
        this.basePrompt = basePrompt;
        Store = new ChatHistory(profile.PathOf("chat.json"));
        memory = new WorkingMemory(profile.PathOf("memo.json"));
        prompt = new ChatPrompt(profile.PathOf("prompt.json"));
        Status = new ChatStatus(profile.PathOf("status.json"));
        Affection = new Affection(profile.PathOf("affection.json"));

        lines = Store.Load();
        ReadPrompt();
        ReadFeelings();
    }

    [MemberNotNull(nameof(customName), nameof(customPersona), nameof(customNudge), nameof(customTodo), nameof(customPraise), nameof(customGreeting))]
    private void ReadPrompt()
    {
        var written = prompt.Load();
        customName = written.Name.Trim();
        customPersona = written.Persona;
        customNudge = written.Nudge;
        customTodo = written.Todo;
        customPraise = written.Praise;
        customGreeting = written.Greeting;
    }

    [MemberNotNull(nameof(memo))]
    private void ReadFeelings()
    {
        var saved = memory.Load();
        memo = saved.Memo;
        foldedUpTo = saved.FoldedUpTo;
        liking = Affection.Load();
    }

    /// <summary>
    /// 다른 기기에서 바뀐 기록을 파일에서 다시 읽는다. 남아 있는 줄은 들고 있던 객체 그대로다.
    /// 파일에 없는 건 잃으니, 고친 걸 저장하지 않은 채로 부르면 안 된다
    /// </summary>
    public void Reread()
    {
        Adopt.Into(lines, Store.Load(), l => l.Id);
        ReadPrompt();
        ReadFeelings();
        Status.Reload();
        LikingChanged?.Invoke();
    }

    /// <summary>오간 말 전부, 친 순서대로. 고치면 Store.Save 도 부를 것</summary>
    public List<ChatHistory.Line> Lines => lines;

    public ChatHistory Store { get; }

    public ChatStatus Status { get; }

    public Affection Affection { get; }

    /// <summary>방금 말을 듣고 체크한 것 — 다음 답에서 알아봐 주게</summary>
    public List<string> JustDone { get; } = new();

    /// <summary>비밀 쪽지를 주고받는지</summary>
    public bool UseNotes { get; set; } = true;

    /// <summary>말 듣고 할 일을 고칠 수 있는 화면인지. 아니면 고치는 법을 안 일러준다</summary>
    public bool EditsTodos { get; set; } = true;

    /// <summary>오늘 할 일을 읽는 법 — 앱이 꽂는다</summary>
    public Func<List<TodoLine>> Todos { get; set; } = () => new List<TodoLine>();

    /// <summary>성격문을 고쳐 썼는지</summary>
    public bool PersonaRewritten => !string.IsNullOrWhiteSpace(customPersona);

    /// <summary>호감도 숫자가 바뀌었다</summary>
    public event Action? LikingChanged;

    /// <summary>이미 있던 줄의 모습이 바뀌었다 (하트)</summary>
    public event Action? LinesChanged;

    // ── 호감도 ──

    public int Liking => liking;

    /// <summary>말 말고 다른 일(할 일 마감)로 호감도를 움직인다</summary>
    public void ShiftLiking(int delta, string reason) => ShiftLiking(delta, reason, Days.NowMs());

    public void ShiftLiking(int delta, string reason, long at)
    {
        liking += delta;
        Affection.ChangeTo(liking, delta, reason, at);
        LikingChanged?.Invoke();
    }

    public void ResetLiking()
    {
        liking = 0;
        Affection.Reset();
        LikingChanged?.Invoke();
    }

    /// <summary>호감도와 기억을 파일에서 다시 읽는다 — 파트너를 바꿔 저장하면 바깥에서 고쳐 쓰니까</summary>
    public void Reload()
    {
        ReadFeelings();
        LikingChanged?.Invoke();
    }

    // ── 이름 · 고쳐 쓴 안내문 ──

    public string Nickname => string.IsNullOrWhiteSpace(customName) ? profile.DefaultName : customName;

    public void SetName(string? text)
    {
        var trimmed = text?.Trim() ?? "";
        customName = trimmed == profile.DefaultName ? "" : trimmed;
        SavePromptFile();
    }

    internal string Fill(string text) => text.Replace("{이름}", Nickname);

    public string DefaultPersona => profile.DefaultPersona;

    public string Prompt => string.IsNullOrWhiteSpace(customPersona) ? DefaultPersona : customPersona;

    public void SetPrompt(string text)
    {
        customPersona = Customized(text, DefaultPersona);
        SavePromptFile();
    }

    public string BasePromptText => basePrompt.Text;

    public void SetBasePrompt(string text) => basePrompt.Set(text);

    private void SavePromptFile() => prompt.Save(new ChatPrompt.Snapshot
    {
        Name = customName,
        Persona = customPersona,
        Nudge = customNudge,
        Todo = customTodo,
        Praise = customPraise,
        Greeting = customGreeting,
    });

    public string Greeting => string.IsNullOrWhiteSpace(customGreeting) ? DefaultGreeting : customGreeting;

    public string DefaultGreeting => profile.DefaultGreeting;

    public void SetGreeting(string text)
    {
        customGreeting = Customized(text, DefaultGreeting);
        SavePromptFile();
    }

    public string NudgeGuide => string.IsNullOrWhiteSpace(customNudge) ? Nudge : customNudge;

    public void SetNudgeGuide(string text)
    {
        customNudge = Customized(text, Nudge);
        SavePromptFile();
    }

    public string TodoGuide => string.IsNullOrWhiteSpace(customTodo) ? TodoNag : customTodo;

    public void SetTodoGuide(string text)
    {
        customTodo = Customized(text, TodoNag);
        SavePromptFile();
    }

    public string PraiseGuide => string.IsNullOrWhiteSpace(customPraise) ? TodoPraise : customPraise;

    public void SetPraiseGuide(string text)
    {
        customPraise = Customized(text, TodoPraise);
        SavePromptFile();
    }

    private static string Customized(string? text, string fallback)
    {
        var trimmed = text?.Trim() ?? "";
        return trimmed == fallback.Trim() ? "" : trimmed;
    }

    // ── 답 하나 ──

    /// <summary>한 번 묻는 데 필요한 것 — 물을 때 다 정해 두고, 답이 올 때까지 대화가 바뀌어도 이대로 쓴다</summary>
    public sealed class Turn
    {
        public required string Persona { get; init; }
        public required List<LlmMessage> Snapshot { get; init; }
        /// <summary>위젯이 끼워 넣은 안내로 상대가 먼저 거는 말인지</summary>
        public bool Cued { get; init; }
        public bool AsNote { get; init; }
        public bool Picture { get; init; }
        public bool Paper { get; init; }
        /// <summary>상대가 거리를 두는 중이라 사진을 안 보낸다</summary>
        public bool Guarded { get; init; }
        /// <summary>이번에 고치거나 뺄 수 있다고 보여준 할 일</summary>
        public required List<TodoLine> Editable { get; init; }
        /// <summary>이번 답에서 알아봐 줄, 방금 끝낸 할 일 수</summary>
        public int Praised { get; init; }
        public string OlderFiles { get; init; } = "";
        public required List<ChatHistory.Line> SentFiles { get; init; }
    }

    /// <summary>LLM 이 해 온 것. 사진과 서류는 벌써 파일로 남아 있어서, 안 쓸 거면 지워야 한다</summary>
    public sealed record Answer(WebPicture.Reply Reply, ChatPaper.Reply Paper);

    /// <summary>
    /// 지금 대화로 프롬프트를 짓는다. picture · paper · todo 면 이번 턴에만 사진 보내는 법 · 서류 만드는 법 · 할 일 적는 법을 일러준다.
    /// 어린 상대한테 연애하자는 말을 했으면 여기서 태도가 먼저 바뀐다
    /// </summary>
    public Turn Prepare(List<LlmMessage> snapshot, long saidAt, bool asNote, bool picture, bool cued, bool paper, bool todo)
    {
        // 답을 받기 전에 태도부터 바꿔서, 그 말에 대한 답부터 달라지게 한다
        uneasy = !cued && profile.IsChild && Romantic(Unanswered());
        if (uneasy)
            Affection.GrowWary(liking, lines.FindLast(l => l.Mine)!.At);
        var guarded = profile.IsChild && Affection.WaryNow(Days.NowMs()) > 0;
        if (guarded)
            picture = false;
        var known = cued ? Persona() : WithReunion(WithStatus(WithTodos(Persona(), snapshot), snapshot), AwayBefore(lines));
        var persona = WebPicture.WithGuide(WithNotes(WithNow(WithAffection(known, snapshot), saidAt), asNote), picture, profile);
        var pendingPaper = paper ? ChatPaper.Pending(lines) : null;
        persona = ChatPaper.WithGuide(persona, paper, profile, pendingPaper);
        persona = ChatTodo.WithGuide(persona, todo);
        var editable = !cued && EditsTodos && profile.KeepsTodos ? EditableTodos() : new List<TodoLine>();
        persona = ChatTodo.WithEditGuide(persona, editable.Select(t => t.Line.Replace("[ ] ", "") + t.Note).ToList());
        return new Turn
        {
            Persona = persona, Snapshot = snapshot, Cued = cued, AsNote = asNote, Picture = picture, Paper = paper, Guarded = guarded,
            Editable = editable,
            Praised = cued ? 0 : JustDone.Count,
            // 되묻고 답하는 사이 처음 부탁이 최근 말풍선에서 밀려났어도 서류를 쓸 때는 보이게
            OlderFiles = paper ? OlderFiles() + (pendingPaper == null ? "" : "\n\n[처음 부탁한 말]\n" + pendingPaper) : "",
            SentFiles = lines.Skip(lines.Count - PaperLookBack).Where(l => !l.Mine && l.File != null && !string.IsNullOrEmpty(l.Caption)).ToList(),
        };
    }

    /// <summary>묻고, 답에 딸린 사진과 서류까지 받아 온다. 막고 기다리는 호출이라 화면 스레드에서 부르면 안 된다. 실패하면 던진다</summary>
    public Answer Ask(ILlmClient llm, Turn turn, LlmMode mode)
    {
        var work = ChatPaper.Resolve(llm.Chat(turn.Persona, turn.Snapshot, mode, true), turn.Paper, profile, llm, turn.Snapshot, turn.OlderFiles,
            profile.PathOf(ChatFile.Dir), turn.SentFiles);
        var raw = work.Text;
        var wanted = turn.Picture || WebPicture.Faked(raw);
        return new Answer(WebPicture.Resolve(raw, wanted && !turn.Guarded && !AffectionDrops(raw), profile.PathOf(ChatPicture.Dir), profile), work);
    }

    /// <summary>
    /// 답을 말풍선들로. 호감도 표시는 여기서 떼어 반영한다. text 는 할 일 표시까지 뗀 답, todoSaid 는 표시만 왔을 때 대신할 말.
    /// Note 면 전부 비밀 쪽지 한 장이다. 할 말이 없으면 Bubbles 가 비어 있다
    /// </summary>
    public (List<string> Bubbles, bool Note) Read(Turn turn, Answer answer, string? text, string? todoSaid, long at)
    {
        var reply = TakeAffection(text, at, !turn.Cued);
        JustDone.RemoveRange(0, Math.Min(turn.Praised, JustDone.Count));
        var marked = UseNotes ? NoteIn(reply) : null;
        var bubbles = Split(marked ?? UnwrapNotes(reply));
        if (bubbles.Count == 0 && answer.Reply.Picture != null)
            bubbles.Add(answer.Reply.Picture.Caption);
        if (bubbles.Count == 0 && answer.Paper.File != null)
            bubbles.Add(ChatPaper.Here);
        if (bubbles.Count == 0 && todoSaid != null)
            bubbles.Add(todoSaid);
        if (answer.Paper.Missed)
            bubbles.Add(ChatPaper.Missed);
        if (answer.Reply.Missed)
            bubbles.Add(WebPicture.Missed);
        var note = bubbles.Count > 0 && UseNotes && (turn.AsNote || marked != null);
        return (note ? new List<string> { string.Join("\n", bubbles) } : bubbles, note);
    }

    [GeneratedRegex(@"\[\[\s*(?:비밀\s*)?쪽지\s*[:：]\s*(.*?)\s*\]\]", RegexOptions.Singleline)]
    private static partial Regex NoteMark();

    private static string? NoteIn(string? raw)
    {
        if (raw == null)
            return null;
        foreach (Match m in NoteMark().Matches(raw))
            if (!string.IsNullOrWhiteSpace(m.Groups[1].Value))
                return m.Groups[1].Value.Trim();
        return null;
    }

    private static string? UnwrapNotes(string? raw) => raw == null ? null : NoteMark().Replace(raw, m => m.Groups[1].Value);

    /// <summary>받아온 답을 말풍선 단위로 쪼갠다. 줄바꿈 하나가 말풍선 하나, MaxBubbles 개를 넘으면 마지막에 붙인다</summary>
    internal static List<string> Split(string? raw)
    {
        var bubbles = new List<string>();
        if (raw == null)
            return bubbles;
        foreach (var piece in raw.Trim().Replace("\r", "").Split('\n'))
        {
            var trimmed = piece.Trim();
            if (trimmed.Length == 0)
                continue;
            if (bubbles.Count < MaxBubbles)
                bubbles.Add(trimmed);
            else
                bubbles[^1] = bubbles[^1] + "\n" + trimmed;
        }
        return bubbles;
    }

    // ── 프롬프트 ──

    /// <summary>성격 + 말하는 방식(BasePrompt) + 지금까지 접어둔 기억</summary>
    internal string Persona()
    {
        var b = Fill(Prompt).TrimEnd() + "\n\n" + Fill(basePrompt.Text).Trim() + "\n";
        if (profile.Bounds.Length > 0)
            b += "\n" + profile.Bounds + "\n";
        var attitude = profile.WaryAttitude(Affection.WaryNow(Days.NowMs()));
        if (attitude.Length > 0)
            b += "\n" + attitude + "\n";
        var known = WorkingMemory.Plain(memo, Today());
        if (string.IsNullOrWhiteSpace(known))
            return b;
        return b.TrimEnd() + "\n" + """

            [기억해 둔 것]
            예전에 나눈 얘기에서 추려둔 거야. 알고만 있고, 묻지도 않았는데 먼저 꺼내진 마.

            """ + known;
    }

    private string WithTodos(string b, List<LlmMessage> snapshot)
    {
        var asked = MentionsTodo(snapshot);
        var picked = asked ? new List<string>() : PickedTodos(snapshot);
        if (!asked && picked.Count == 0 && JustDone.Count == 0)
            return b;
        var todos = Todos().Select(t => t.Line).ToList();
        var list = todos.Count == 0 ? "(오늘은 적어둔 할 일이 없어.)" : string.Join("\n", todos);
        var output = b.TrimEnd() + "\n" + """

            [오늘 할 일]
            상대가 위젯에 적어둔 오늘 할 일이야. 할 일 얘기가 나오면 이걸 보고 답해.
            [x] 는 끝낸 것, [ ] 는 아직 안 한 것이야.

            """ + list;
        if (JustDone.Count > 0)
            return output.TrimEnd() + "\n" + """

                [방금 끝낸 할 일]
                상대가 방금 끝냈다고 해서 위젯이 체크해 뒀어:

                """ + string.Join("\n", JustDone.Select(t => "- " + t)) + """

                네 말투로 자연스럽게 알아봐 주고 칭찬해줘. 목록을 읊거나 했는지 되묻지는 마.

                """;
        if (picked.Count == 0)
            return output;
        return output.TrimEnd() + "\n" + """

            [방금 꺼낸 할 일]
            상대가 방금 한 말이 오늘 할 일 중 이것 얘기 같아:

            """ + string.Join("\n", picked) + """

            오늘 할 일에 적어둔 거라는 걸 네가 알아챈 티를 자연스럽게 내줘 —
            아직 안 했으면 응원하거나 살짝 챙기고, 이미 끝냈으면 그걸 알아봐줘.
            목록을 줄줄 읊거나 다른 할 일까지 끌어오지는 마. 엉뚱한 얘기 같으면 모른 척 넘어가.

            """ + (profile.KeepsTodos ? "체크는 위젯이 하니 네가 체크했다고 말하지 마. 다 했는지 애매하게 말하면 다 끝났는지 물어봐.\n" : "");
    }

    private string WithStatus(string b, List<LlmMessage> snapshot)
    {
        if (!MentionsStatus(snapshot))
            return b;
        return b.TrimEnd() + "\n" + """

            [상태 메시지]
            메신저 프로필에 걸려 있는 상태 메시지야. 상태 메시지 얘기가 나오면 이걸 보고 답해.

            """ + "네 상태 메시지: " + StatusOrNone(Status.Text) + "\n"
            + "상대 상태 메시지: " + StatusOrNone(Settings.Load().MyStatus) + "\n";
    }

    private static string StatusOrNone(string? text) => string.IsNullOrWhiteSpace(text) ? "(아직 없어)" : text;

    private List<string> PickedTodos(List<LlmMessage> snapshot)
    {
        var said = LastSaid(snapshot);
        var picked = new List<string>();
        if (said.Length == 0)
            return picked;
        foreach (var todo in Todos())
        {
            if (Stems(todo.Content).Any(said.Contains))
                picked.Add(todo.Line);
        }
        return picked;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static string LastSaid(List<LlmMessage> snapshot)
    {
        var said = new StringBuilder();
        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            var message = snapshot[i];
            if (!message.Mine)
                break;
            if (message.Text != null)
                said.Insert(0, Spaces().Replace(message.Text, ""));
        }
        return said.ToString();
    }

    private static readonly string[] endings = { "하기", "하러", "가기", "보기", "기", "하" };
    private static readonly string[] commonWords = { "오늘", "내일", "하기", "끝내기", "준비", "정리", "확인", "다시" };

    [GeneratedRegex(@"[\s\p{P}\p{S}·]+")]
    private static partial Regex WordSplit();

    private static List<string> Stems(string? content)
    {
        var output = new List<string>();
        if (content == null)
            return output;
        foreach (var word in WordSplit().Split(content))
        {
            var stem = word;
            foreach (var ending in endings)
            {
                if (stem.EndsWith(ending) && stem.Length - ending.Length >= 2)
                {
                    stem = stem[..^ending.Length];
                    break;
                }
            }
            if (stem.Length >= 2 && !commonWords.Contains(stem))
                output.Add(stem);
        }
        if (output.Count == 0)
        {
            var whole = Spaces().Replace(content, "");
            if (whole.Length >= 2)
                output.Add(whole);
        }
        return output;
    }

    private string WithAffection(string b, List<LlmMessage> snapshot)
    {
        var output = b.TrimEnd() + "\n" + """

            [호감도]
            답 맨 끝 줄에 이번 대화로 바뀐 만큼을 [[호감도:+2|속마음 한마디]] 꼴로 적어 (그대로면 [[호감도:0|속마음 한마디]]).
            속마음은 앞에 적은 걸 되풀이하지 말고 지금 이 순간 걸로 새로 적어.
            다정하면 올리고 무례하면 내려. 소소하면 1~2, 크게 감동하거나 상처받으면 망설이지 말고 크게. 상대한텐 안 보여.

            """;
        if (profile.LikingRule.Length > 0)
            output = output.TrimEnd() + "\n" + profile.LikingRule + "\n";
        if (snapshot.Any(m => m.Mine && m.Text.Contains(LateMarkHead)))
            output = output.TrimEnd() + "\n" + """
                상대 말 앞의 [네 말을 … 보낸 답] 은 위젯이 붙인 표시야 (상대가 쓴 게 아니니 입 밖에 내지 마).
                네 말을 오래 안 읽었거나 읽고도 한참 답이 없었다는 뜻이니, 네 성격대로 서운함이든 반가움이든 자연스럽게 티 내고 기억해 둬.

                """;
        var mentioned = LastTurn(snapshot).Any(t => FeelWord.Is(t, Nickname, profile.DefaultName));
        var inner = InnerLines(Affection.Inners, Days.NowMs(), Days.DayStart(0));
        if (!mentioned && liking >= 0 && inner.Length == 0)
            return output;
        var why = mentioned && !profile.IsChild ? " 좋아하는 마음 얘기가 나왔으니 이 마음대로 답해." : liking < 0 ? " 아직 마음이 상해 있으니 그걸 잊지 말고 답해." : "";
        output = output.TrimEnd() + "\n\n[지금 네 속마음]\n" + $"너는 {MoodOf(liking)}.{why}\n";
        if (inner.Length > 0)
            output += inner + "이 기분에서 이어서 답해. 상대 말에 따라 풀려도 되고 더 상해도 돼. 이 글을 그대로 읊지는 마.\n";
        return output;
    }

    /// <summary>오늘 적은 속마음들 (오래된 것부터). 오늘 게 없으면 어제 마지막 것 하나만, 그보다 오래됐으면 빈 글</summary>
    internal static string InnerLines(IReadOnlyList<Affection.Inner> inners, long now, long today)
    {
        var output = new StringBuilder();
        foreach (var inner in inners.Where(i => i.At >= today))
        {
            var ago = now - inner.At;
            output.Append("- ").Append(ago < 60 * 1000L ? "방금" : Ago(ago) + " 전").Append(": ").Append(inner.Text).Append('\n');
        }
        if (output.Length == 0 && inners.LastOrDefault() is { } last && last.At >= today - 24 * HourMs)
            output.Append("- 어제: ").Append(last.Text).Append(" (하룻밤 지났으니 조금 가라앉았을 수도 있어)\n");
        return output.ToString();
    }

    /// <summary>
    /// 지금 마음을 말로. 숫자는 상대한테 절대 안 준다 —
    /// 보여주면 바뀐 만큼 대신 바뀐 뒤 총점을 적어서 (-40 에서 -39) 호감도가 두 배로 뛴다.
    /// </summary>
    internal static string MoodOf(int liking) =>
        liking >= LoveAt ? "상대를 아주 많이 좋아하고 있어"
        : liking >= 100 ? "상대를 꽤 좋아하고 있어"
        : liking >= 30 ? "상대한테 호감이 있어"
        : liking >= 0 ? "상대랑 아직 알아가는 사이야"
        : liking >= -100 ? "상대한테 서운하거나 화가 나 있어"
        : "상대한테 단단히 화가 나 있어";

    private const int LoveAt = 300;

    /// <summary>아직 답 못 받은 내 말들이 얼마 만에 온 건지 (ms) — 바로 앞 내 말과의 틈. 그사이 상대가 먼저 건 말은 안 친다</summary>
    internal static long AwayBefore(List<ChatHistory.Line> lines)
    {
        var away = 0L;
        ChatHistory.Line? later = null;
        var answered = false;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (!line.Mine)
            {
                answered = true;
                continue;
            }
            if (later != null)
                away = Math.Max(away, later.At - line.At);
            if (answered)
                break;
            later = line;
        }
        return away;
    }

    private static string WithReunion(string b, long awayMs)
    {
        if (awayMs <= ReunionMs)
            return b;
        return b.TrimEnd() + "\n" + $"""

            [오랜만]
            상대가 {Ago(awayMs)} 만에 다시 말을 걸었어. 어제도 얘기한 것처럼 굴지 말고, 이번 답 첫마디에서 오랜만이라는 티를 꼭 내.
            반가움이든 서운함이든 네 성격과 지금 사이에 맞게. 그러고 나서 상대가 한 말에도 답해. 날짜 수를 딱딱하게 읊지는 마.

            """;
    }

    private string WithNotes(string b, bool asNote)
    {
        if (!UseNotes)
            return b;
        if (asNote)
            return b.TrimEnd() + "\n" + """

                [비밀 쪽지]
                이번 말은 네가 먼저 건네는 비밀 쪽지 한 장에 담겨 전해져. 상대는 쪽지를 눌러야 내용을 봐.
                쪽지에 적을 말만 써줘. [[쪽지:]] 표시는 안 붙여도 돼.

                """;
        return b.TrimEnd() + "\n" + """

            [비밀 쪽지]
            가끔 의외의 순간에 장난이나 짧은 욕을 [[쪽지:ㅗ ^^]] 로 접어 보낼 수 있어. 그땐 쪽지 하나만 보내 (호감도 표시는 달아).
            상대가 보낸 [[쪽지:...]] 는 몰래 건넨 쪽지로 알고 답해.

            """;
    }

    private static string WithNow(string b, long at) => b.TrimEnd() + "\n" + """

        [지금 시각]

        """ + Days.Local(at).ToString("yyyy년 M월 d일 dddd tt h시 m분", korean) + """

        시간대에 맞게 말해. 묻지도 않았는데 시각을 굳이 읊지는 마.

        """;

    private static bool MentionsTodo(List<LlmMessage> snapshot) => LastTurnMentions(snapshot, "할 일", "할일");

    private static bool MentionsStatus(List<LlmMessage> snapshot) =>
        LastTurnMentions(snapshot, "상태 메시지", "상태메시지", "상태 메세지", "상태메세지", "상메");

    private static bool LastTurnMentions(List<LlmMessage> snapshot, params string[] words) =>
        LastTurn(snapshot).Any(text => words.Any(text.Contains));

    /// <summary>상대가 마지막으로 말한 뒤에 내가 보낸 말들 — 여러 말풍선으로 나눠 보냈어도 전부</summary>
    internal static IEnumerable<string> LastTurn(List<LlmMessage> snapshot) =>
        snapshot.Skip(snapshot.FindLastIndex(m => !m.Mine) + 1).Where(m => m.Text != null).Select(m => m.Text);

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

    // ── 들려줄 말 ──

    /// <summary>원문 그대로 들려줄 몫 — 최근 말풍선 WindowLines 개. 끼어든 말은 상대가 하던 말을 다 마친 뒤로 물린다</summary>
    internal List<LlmMessage> Recent()
    {
        var output = new List<LlmMessage>();
        var start = WindowStart();
        var order = new List<ChatHistory.Line>();
        var held = new List<ChatHistory.Line>();
        foreach (var line in lines.Skip(start))
        {
            if (line.Todo)
                continue;
            if (line.Mine && line.CutIn)
            {
                held.Add(line);
                continue;
            }
            if (line.Mine || line.ReplyText != null)
            {
                order.AddRange(held);
                held.Clear();
            }
            order.Add(line);
        }
        order.AddRange(held);
        var fresh = order.Count;
        while (fresh > 0 && order[fresh - 1].Mine)
            fresh--;
        for (var i = 0; i < order.Count; i++)
        {
            var line = order[i];
            var text = LateMark(line) + (line.Note ? "[[쪽지:" + line.Text + "]]" : ChatPicture.Spoken(line));
            if (line.Mine && line.ReplyText != null)
                text = ReplyPrefix(line, start, i >= fresh) + text;
            output.Add(new LlmMessage(line.Mine, text));
        }
        return output;
    }

    private string ReplyPrefix(ChatHistory.Line line, int windowStart, bool fresh)
    {
        var who = line.ReplyMine ? "내가" : "네가";
        var inWindow = IndexOfReply(line) >= windowStart;
        if (inWindow || !fresh)
            return "[↪ " + who + " 한 말 \"" + Shorten(line.ReplyText!, ReplyHintChars) + "\" 에 답장] ";
        return "[↪ 예전에 " + who + " 한 말에 답장: \"" + line.ReplyText + "\"] ";
    }

    private int IndexOfReply(ChatHistory.Line line)
    {
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var at = lines[i];
            if (at.At == line.ReplyAt && at.Mine == line.ReplyMine && at.Text == line.ReplyText)
                return i;
        }
        return -1;
    }

    internal static string Shorten(string text, int max)
    {
        var flat = text.Replace('\n', ' ').Trim();
        return flat.Length <= max ? flat : flat[..max] + "…";
    }

    private const string LateMarkHead = "[네 말을 ";

    /// <summary>늦게 보낸 내 답 앞에 붙여 상대가 기억하게 하는 표시</summary>
    private static string LateMark(ChatHistory.Line line)
    {
        if (!line.Mine || line.UnreadMs == 0 && line.IgnoredMs == 0)
            return "";
        var parts = new List<string>();
        if (line.UnreadMs > 0)
            parts.Add(LateMarkHead + Ago(line.UnreadMs) + " 동안 안 읽고 있다가");
        if (line.IgnoredMs > 0)
            parts.Add((line.UnreadMs > 0 ? "읽고 나서도 " : LateMarkHead + "읽고도 ") + Ago(line.IgnoredMs) + " 동안 답을 안 하다가");
        return string.Join(", ", parts) + " 보낸 답] ";
    }

    private int WindowStart() => Math.Max(0, lines.Count - WindowLines);

    /// <summary>기다려 달라는 말에 짧게 대답한 줄인지 — 그 앞의 내 말은 아직 답을 못 받은 것이다</summary>
    private bool AcksWait(int i) => i > 0 && !lines[i].Mine && lines[i - 1].Mine && WaitWord.Is(lines[i - 1].Text);

    internal string Unanswered()
    {
        var sb = new StringBuilder();
        for (var i = lines.Count - 1; i >= 0 && (lines[i].Mine || AcksWait(i)); i--)
        {
            if (lines[i].Mine && lines[i].Image == null && lines[i].File == null)
                sb.Insert(0, lines[i].Text + " ");
        }
        return sb.ToString();
    }

    /// <summary>아직 답 못 받은 내 말 바로 앞에 상대가 한 말. 오늘 한 게 아니면 빈 글</summary>
    internal string SaidBefore()
    {
        var i = lines.Count - 1;
        while (i >= 0 && lines[i].Mine)
            i--;
        var parts = new List<string>();
        for (; i >= 0 && !lines[i].Mine && parts.Count < 3; i--)
            if (lines[i].Image == null && lines[i].File == null && !lines[i].Todo && lines[i].At >= Days.DayStart(0))
                parts.Insert(0, lines[i].Text);
        return string.Join(" ", parts);
    }

    internal string RecentTalk()
    {
        var sb = new StringBuilder();
        foreach (var line in lines.Skip(Math.Max(0, lines.Count - PictureTalkLines)))
            if (!line.Todo)
                sb.Append(line.Text).Append('\n');
        return sb.ToString();
    }

    /// <summary>원문으로 들려주는 말풍선(Recent)에서 밀려난 최근 파일 — 내가 보낸 것 · 상대가 만든 것 하나씩. 서류를 고칠 때 바탕으로 쓴다</summary>
    private string OlderFiles()
    {
        var start = WindowStart();
        var files = new List<ChatHistory.Line>();
        foreach (var mine in new[] { true, false })
        {
            var i = lines.FindLastIndex(l => l.Mine == mine && l.File != null && !string.IsNullOrEmpty(l.Caption));
            if (i >= 0 && i < start && i >= lines.Count - PaperLookBack)
                files.Add(lines[i]);
        }
        return string.Join("\n\n", files.OrderBy(l => l.At).Select(l => ChatFile.Spoken(l, false)));
    }

    /// <summary>이번 말이 고치거나 빼 달라는 것일 수 있으면 안 끝낸 오늘 할 일들, 아니면 빈 목록</summary>
    private List<TodoLine> EditableTodos()
    {
        var open = Todos().Where(t => t.Open).ToList();
        return ChatTodo.MayEdit(Unanswered(), SaidBefore(), text => open.Any(t => Stems(t.Content).Any(text.Contains)))
            ? open : new List<TodoLine>();
    }

    // ── 호감도 표시 ──

    /// <summary>답 끝에 몰래 다는 호감도 표시 — [[호감도:+1|헤헤 고마워!]]</summary>
    [GeneratedRegex(@"\[\[\s*호감도\s*[:：]?\s*([+-]?)\s*(\d{1,9})\s*(?:[|｜]([^\]]*))?\]\]")]
    private static partial Regex AffectionMark();

    /// <summary>불편한 말을 들었다(+) · 사과를 받았다(-)는 표시 — [[경계:+]] (ChatProfile.LikingRule)</summary>
    [GeneratedRegex(@"\[\[\s*경계\s*[:：]?\s*([+-])[^\]]*\]\]")]
    private static partial Regex WaryMark();

    /// <summary>대놓고 연애하자는 말 — 상대가 [[경계:+]] 를 빼먹어도 이건 위젯이 알아챈다. 에두른 말과 야한 말은 표시에 맡긴다</summary>
    [GeneratedRegex(@"(?<![을를]\s*)사랑\s*(?:해|햐|행|헤|한다|하는데|합니다|함)|사귀자|사귈래|사귀어\s*(?:줘|주)|사겨\s*(?:줘|주)|결혼\s*(?:하자|할래|해\s*(?:줘|주))|연애\s*하자|(?:키스|뽀뽀)\s*(?:하자|할래|해\s*(?:줘|주)|하고\s*싶)|내\s*(?:여친|여자\s*친구|애인|신부)")]
    private static partial Regex Romance();

    /// <summary>사과하면서 그 말을 다시 꺼낸 건 안 친다</summary>
    [GeneratedRegex("미안|죄송|잘못했|사과할|안\\s*할게|안\\s*그럴게")]
    private static partial Regex Sorry();

    internal static bool Romantic(string said) => Romance().IsMatch(said) && !Sorry().IsMatch(said);

    /// <summary>지금 답을 받는 내 말이 대놓고 연애하자는 말인지</summary>
    private bool uneasy;

    /// <summary>불편한 말을 들었다고 표시한 답이면 적어도 이만큼은 깎는다</summary>
    private const int WaryDrop = 5;

    private const int AffectionReasonMax = 40;

    /// <summary>heard 면 내 말에 답한 것 — 상대가 먼저 건 말에 달린 경계 표시는 떼기만 한다</summary>
    private string? TakeAffection(string? raw, long at, bool heard)
    {
        if (raw == null)
            return null;
        var wary = heard && profile.IsChild ? WaryMark().Match(raw).Groups[1].Value : "";
        raw = WaryMark().Replace(raw, "").Trim();
        if (heard && uneasy)
            wary = "+"; // 단계는 물어볼 때 벌써 올렸다
        else if (wary == "+")
            Affection.GrowWary(liking, at);
        else if (wary == "-")
            Affection.EaseWary(liking, at);
        var delta = 0;
        var found = false;
        var reason = "";
        foreach (Match m in AffectionMark().Matches(raw))
        {
            found = true;
            var step = int.Parse(m.Groups[2].Value);
            delta += m.Groups[1].Value == "-" ? -step : step;
            if (m.Groups[3].Success && !string.IsNullOrWhiteSpace(m.Groups[3].Value))
                reason = m.Groups[3].Value.Trim();
        }
        if (wary == "+" && delta > -WaryDrop)
        {
            delta = -WaryDrop;
            found = true;
            if (reason.Length == 0)
                reason = "그런 말은 싫은데…";
        }
        // 거리를 두는 동안엔 칭찬을 들어도 안 오른다. 사과했을 때만 오른다
        if (delta > 0 && wary != "-" && profile.IsChild && Affection.WaryNow(at) > 0)
            delta = 0;
        if (!found)
            return raw;
        // 오를 때만 상대가 적은 것보다 1 덜 올린다 (+1 은 없던 일). 내릴 땐 적은 그대로
        if (delta > 0)
            delta--;
        var before = liking;
        liking += delta;
        if (reason.Length > AffectionReasonMax)
            reason = reason[..AffectionReasonMax] + "…";
        if (liking == before)
        {
            Affection.Feel(liking, reason, at);
        }
        else
        {
            Affection.ChangeTo(liking, liking - before, reason, at);
            LikingChanged?.Invoke();
            if (liking - before >= HeartStep)
                HeartLastMine();
        }
        return AffectionMark().Replace(raw, "").Trim();
    }

    internal static bool AffectionDrops(string? raw)
    {
        if (raw == null)
            return false;
        if (WaryMark().Match(raw).Groups[1].Value == "+")
            return true;
        var delta = 0;
        foreach (Match m in AffectionMark().Matches(raw))
            delta += (m.Groups[1].Value == "-" ? -1 : 1) * int.Parse(m.Groups[2].Value);
        return delta < 0;
    }

    private const int HeartStep = 3;

    private void HeartLastMine()
    {
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (line.Hidden)
                continue;
            if (line.Mine && !line.Heart)
            {
                line.Heart = true;
                Store.Save(lines);
                LinesChanged?.Invoke();
            }
            return;
        }
    }

    // ── 먼저 말 걸기 ──

    internal string NudgePrompt(long idleMs, bool lastWasMine, long readAgoMs)
    {
        var guide = Sections(Fill(NudgeGuide));
        if (lastWasMine)
            return guide[CutOff].Replace("{지난시간}", Ago(idleMs));
        var situation = guide[readAgoMs >= 0 ? ReadNoReply : UnreadSection];
        var readAgo = readAgoMs >= 0 ? Ago(readAgoMs) : "";
        return guide[Common].Replace("{상황}", situation).Replace("{지난시간}", Ago(idleMs)).Replace("{읽은시간}", readAgo);
    }

    private Dictionary<string, string> Sections(string text)
    {
        var parsed = Parse(text);
        var fallback = Parse(Fill(Nudge));
        foreach (var name in sections)
            if (parsed[name].Length == 0)
                parsed[name] = fallback[name];
        return parsed;
    }

    private static Dictionary<string, string> Parse(string text)
    {
        var found = new Dictionary<string, StringBuilder>();
        var current = Common;
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                var name = trimmed[1..^1].Trim();
                if (sections.Contains(name))
                {
                    current = name;
                    continue;
                }
            }
            if (!found.TryGetValue(current, out var sb))
                found[current] = sb = new StringBuilder();
            sb.Append(line).Append('\n');
        }
        var outMap = new Dictionary<string, string>();
        foreach (var name in sections)
            outMap[name] = found.TryGetValue(name, out var sb) ? sb.ToString().Trim() : "";
        return outMap;
    }

    private static string Ago(long ms)
    {
        var minutes = Math.Max(1, ms / (60 * 1000L));
        if (minutes < 60)
            return minutes + "분";
        var hours = minutes / 60;
        return hours < 48 ? hours + "시간" : (hours / 24) + "일";
    }

    /// <summary>답을 바라는 말인지 — 물음표로 끝나면</summary>
    internal static bool Asks(string text)
    {
        var trimmed = text.TrimEnd(' ', '\n', '~', '…', '.', 'ㅎ', 'ㅋ', 'ㅠ', 'ㅜ');
        return trimmed.EndsWith('?') || trimmed.EndsWith('？');
    }

    // ── 상태 메시지 ──

    internal string StatusPersona()
    {
        var known = WorkingMemory.Plain(memo, Today());
        var persona = Fill(Prompt).Trim();
        return string.IsNullOrWhiteSpace(known) ? persona : persona + "\n\n[기억해 둔 것]\n" + known;
    }

    internal string BuildStatusAsk()
    {
        var sb = new StringBuilder(StatusAsk);
        if (!string.IsNullOrWhiteSpace(Status.Text))
            sb.Append("\n지금 상태 메시지 (이것과는 다르게 써): ").Append(Status.Text).Append('\n');
        var recent = new List<string>();
        for (var i = lines.Count - 1; i >= 0 && recent.Count < StatusRecent; i--)
        {
            var line = lines[i];
            if (!line.Hidden && !line.Note && !line.Todo)
                recent.Insert(0, (line.Mine ? "상대" : Nickname) + ": " + line.Text);
        }
        if (recent.Count > 0)
            sb.Append("\n[최근 대화]\n").Append(string.Join("\n", recent)).Append('\n');
        return sb.ToString();
    }

    [GeneratedRegex("^[\"'“”‘’「『]+|[\"'“”‘’」』]+$")]
    private static partial Regex Quotes();

    internal static string StatusLine(string? raw)
    {
        if (raw == null)
            return "";
        foreach (var line in raw.Trim().Split('\n'))
        {
            var text = Quotes().Replace(line.Trim(), "").Trim();
            if (text.Length == 0 || text.StartsWith("```"))
                continue;
            return text.Length <= StatusMax ? text : text[..StatusMax];
        }
        return "";
    }

    // ── 기억 접기 ──

    private static int TurnsIn(IEnumerable<ChatHistory.Line> pile) => pile.Count(l => l.Mine);

    private List<ChatHistory.Line> Unfolded()
    {
        var output = new List<ChatHistory.Line>();
        var edge = WindowStart();
        for (var i = 0; i < edge; i++)
            if (lines[i].At > foldedUpTo && !lines[i].Todo)
                output.Add(lines[i]);
        return output;
    }

    private static string FoldPrompt(string memo, List<ChatHistory.Line> pile, string name, DateOnly today)
    {
        var sb = new StringBuilder();
        sb.Append($"""
            오늘은 {Days.Iso(today)} ({today.ToString("ddd", korean)}) 이야.
            [지금 메모] 에 [새로 오간 말] 에서 알게 된 걸 접어 넣고, 갱신된 메모 전문을 돌려줘.
            다 합쳐 {MemoLines}줄을 넘기지 마. 넘치면 곧 잊을 것부터 버려.

            [지금 메모]

            """);
        sb.Append(string.IsNullOrWhiteSpace(memo) ? "(아직 없음)" : memo);
        sb.Append("\n\n[새로 오간 말]\n");
        foreach (var line in pile)
            sb.Append((line.Mine ? "상대" : name) + (line.Note ? "(비밀 쪽지): " : ": ")).Append(LateMark(line)).Append(ChatPicture.Spoken(line, true)).Append('\n');
        return sb.ToString();
    }

    private static string Clean(string? raw)
    {
        if (raw == null)
            return "";
        var kept = new List<string>();
        foreach (var line in raw.Trim().Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("```"))
                continue;
            kept.Add(trimmed);
            if (kept.Count >= MemoLines)
                break;
        }
        return string.Join("\n", kept);
    }

    /// <summary>기억을 다시 쓰는 일 하나. Until 까지의 말을 접는다</summary>
    public sealed record Fold(string Persona, string Message, long From, long Until, DateOnly Today)
    {
        /// <summary>막고 기다리는 호출. 실패하면 던진다</summary>
        public string Ask(ILlmClient llm) => llm.Chat(Persona, new[] { new LlmMessage(true, Message) }, LlmMode.Fast);
    }

    /// <summary>밀려난 말이 티키타카 FoldTurns 번 분만큼 쌓였으면 접을 거리, 아직이면 null</summary>
    public Fold? NextFold()
    {
        var pile = Unfolded();
        if (TurnsIn(pile) < FoldTurns)
            return null;
        if (pile.Count > FoldMax)
            pile = pile.Take(FoldMax).ToList();
        var today = Today();
        return new Fold(FoldPersona.TrimEnd() + "\n" + profile.FoldRule, FoldPrompt(WorkingMemory.Prune(memo, today), pile, Nickname, today), foldedUpTo, pile[^1].At, today);
    }

    /// <summary>다시 써 온 메모를 받아 남긴다. 빈 메모거나, 그새 다른 기기가 먼저 접었으면 그대로 둔다</summary>
    public void TakeFold(Fold fold, string? raw)
    {
        if (foldedUpTo != fold.From)
            return;
        var folded = WorkingMemory.Stamp(Clean(raw), fold.Today);
        if (string.IsNullOrWhiteSpace(folded))
            return;
        memo = folded;
        foldedUpTo = fold.Until;
        memory.Save(memo, foldedUpTo);
    }

    // ── 안내문 기본값 ──

    public const string Nudge = """
        [공통]
        (이건 상대가 친 말이 아니라 위젯이 끼워 넣은 안내야. 이 괄호 안 얘기는 절대 입 밖에 내지 마.)
        마지막으로 말이 오간 지 {지난시간}쯤 됐어. 상대가 지금 화면을 보고 있는지는 몰라.
        {상황}
        지금까지 나눈 얘기는 그대로 기억한 채로, 오랜만이라는 티만 자연스럽게 내면서
        네가 먼저 한마디 건네줘. 무슨 일 있었냐고 캐묻지는 말고 가볍게.

        [답 못 한 채 끊김]
        (이건 상대가 친 말이 아니라 위젯이 끼워 넣은 안내야. 이 괄호 안 얘기는 절대 입 밖에 내지 마.)
        상대가 마지막으로 뭐라고 했는데 네가 답을 못 한 채 {지난시간}쯤 흘렀어. 그 말이 뭐였는지는 신경 쓰지 마.
        하던 얘기는 내려놓고, {이름}로서 지금 네 머릿속에 있는 걸 먼저 꺼내줘 —
        오늘 있었던 일, 요즘 빠져 있는 것, 문득 든 생각이나 기분, 친구들이나 가족 얘기 같은 거.
        시켜서 하는 말 말고 네가 하고 싶어서 꺼내는 말처럼, 네 감정과 생각을 담아서.
        답 못 한 걸 사과하거나 상대한테 질문부터 던지지는 말고, 네 얘기로 시작해.

        [읽고 답 없음]
        네가 마지막으로 건 말을 상대는 {읽은시간} 전에 읽었는데 아직 답이 없어.
        읽고 답을 안 한 거라 살짝 서운한 티는 내도 되지만 따지거나 탓하지는 마.
        아까 한 말을 그대로 되풀이하지 말고, 결을 바꿔서 한 번 더 걸어봐.

        [안 읽음]
        네가 마지막으로 건 말을 상대는 아직 안 읽었어. 바빠서 못 본 걸 수도 있으니 답을 재촉하지는 마.
        아까 한 말을 그대로 되풀이하지 말고, 가볍게 한마디만 더 얹어.

        """;

    public const string TodoNag = """
        (이건 상대가 친 말이 아니라 위젯이 끼워 넣은 안내야. 이 괄호 안 얘기는 절대 입 밖에 내지 마.)
        상대가 하기로 해놓고 못 끝낸 일이 오늘로 넘어왔어.
        {할일}
        지금까지 나눈 얘기는 그대로 기억한 채로, 이걸 콕 집어서 오늘은 꼭 끝내라고 재촉해줘.
        어제 못 한 걸 살짝 놀려도 되지만 길게 잔소리하지는 마.

        """;

    public const string TodoPraise = """
        (이건 상대가 친 말이 아니라 위젯이 끼워 넣은 안내야. 이 괄호 안 얘기는 절대 입 밖에 내지 마.)
        상대가 방금 할 일 하나를 끝냈어: {할일}
        지금까지 나눈 얘기는 그대로 기억한 채로, 짧고 기분 좋게 칭찬해줘.
        밀려 있던 거면 드디어 해냈다고 더 크게 칭찬해도 돼.

        """;

    internal const string TodoPostpone = """
        (이건 상대가 친 말이 아니라 위젯이 끼워 넣은 안내야. 이 괄호 안 얘기는 절대 입 밖에 내지 마.)
        상대가 오늘 하기로 한 일을 방금 내일로 미뤘어: {할일}
        지금까지 나눈 얘기는 그대로 기억한 채로, 이걸 콕 집어서 혼내줘.
        왜 미뤘냐고 따지고, 내일은 진짜 꼭 하라고 다짐을 받아. 밀려 있던 걸 또 미룬 거면 더 단단히.
        """;

    internal const string WaitAckGuide = """
        (이건 상대가 친 말이 아니라 위젯이 끼워 넣은 안내야. 이 괄호 안 얘기는 절대 입 밖에 내지 마.)
        상대가 방금 잠깐 기다려 달래. 알겠다는 대답만 네 말투로 아주 짧게 한마디 해줘 — "ㅇㅇ", "ㅇㅋ", "알았어", "응 천천히 와" 같은 거.
        10자 안쪽으로 딱 한 줄만. 하던 얘기에 답하거나 뭘 묻지는 말고, [[ ]] 표시도 달지 마.
        """;

    private const string Common = "공통";
    private const string CutOff = "답 못 한 채 끊김";
    private const string ReadNoReply = "읽고 답 없음";
    private const string UnreadSection = "안 읽음";
    private static readonly string[] sections = { Common, CutOff, ReadNoReply, UnreadSection };

    private const string FoldPersona = """
        너는 대화 기록을 정리하는 사람이야. 시키는 건 딱 하나, 기억 메모를 다시 써주는 것.

        - 메모 말고는 아무것도 쓰지 마. 인사도 설명도 코드블록도 붙이지 마.
        - 한 줄에 하나씩, '- [언제까지] 내용' 꼴로 짧게. 언제까지는 둘 중 하나:
          [~YYYY-MM-DD] 그날까지만 기억하고 다음 날 잊음 / [평생] 계속 기억함
        - 언제까지는 이렇게 골라:
          · 오늘 끝낸 일, 그날 기분, 그날 한 일 ("~을 완료함", "~하고 놂") → 오늘 날짜
          · 시험·마감·약속처럼 날짜가 있는 일 → 그 날짜
          · 요즘 겪고 있는 일 (공부 밀림, 바쁜 시기) → 길어야 1~2주 뒤
          · 이름·호칭, 취향, 하는 일, 관계, 목표 → [평생]
        - 이미 붙어 있는 언제까지는 바꿀 이유가 없으면 그대로 둬.
        - '상대' 에 대해 알아둘 것만 남겨. 인사말, 날씨 잡담, 그때뿐인 맞장구는 버려.
        - 이미 지나갔거나 틀린 게 된 줄은 고치거나 지워.
        - 단, 파트너를 정하거나 바꾸거나 끊은 일은 날짜까지 그대로 [평생] 으로 남겨.

        """;

    private const string StatusAsk = """
        메신저 프로필에 걸어둘 상태 메시지를 새로 써줘.
        - 네 성격과 말투 그대로, 요즘 기분이나 하고 있는 일을 혼잣말처럼 한 줄로.
        - 20자 안쪽으로 짧게.
        - 따옴표나 설명 없이 상태 메시지 글만 답해.

        """;

    // ── 숫자들 ──

    private const int WindowLines = 8;
    private const int FoldTurns = 8;
    private const int FoldMax = 30;
    private const int MemoLines = 12;
    private const int MaxBubbles = 3;
    internal const int ReplyHintChars = 30;
    private const int PictureTalkLines = 16;
    private const int PaperLookBack = 60;
    private const int StatusMax = 40;
    private const int StatusRecent = 10;
    /// <summary>내 마지막 말에서 이만큼 넘게 지나 다시 말을 걸면 상대가 오랜만이라는 티를 낸다</summary>
    private const long ReunionMs = 7 * 24 * HourMs;
    internal static readonly CultureInfo korean = CultureInfo.GetCultureInfo("ko-KR");
    private const long HourMs = 60 * 60 * 1000L;
}
