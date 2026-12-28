using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Llm;
using Kyubey.Ui;

namespace Kyubey.Chat;

/// <summary>
/// 오른쪽 아래 상대 그림을 누르면 열리는 수다 화면 (Java 판 ChatPane 그대로).
///
/// 카카오톡처럼 내 말은 오른쪽, 상대 말은 왼쪽. 입력칸은 한 줄이고 Enter 로 보낸다. 상대가 서 있는 오른쪽 세로줄은
/// 통째로 비워둬서 말풍선도 입력칸도 그림 왼쪽에서 끝난다 (얼마나 비울지는 Main 이 ReserveRight 로 알려준다).
///
/// 오간 말은 ChatHistory 가 파일에 남기고, 화면에 그리는 근거도 그 목록(lines) 하나뿐이다.
/// 상대 답은 한 번에 받아서 말풍선 1~3개로 끊어 뜸을 들이며 하나씩 올린다 (Split · Say).
/// 모델한테는 최근 말풍선 WindowLines 개만 원문으로 주고, 그 앞은 WorkingMemory 에 접어둔 메모로 대신 들려준다.
///
/// 실패하면 아무것도 안 띄우고 pending 으로 기억만 해둔 뒤, 다음에 입력칸이 포커스를 받을 때 다시 던진다.
/// 수다 화면 밖에서 올라온 상대 말은 안 읽은 말로 세어 Main 이 그림 옆 배지로 띄운다.
/// 한참 조용하면 상대가 먼저 말을 건다 (MaybeNudge, 하루 한 번). "채팅 삭제" 뒤엔 원칙적으로 입을 다문다 (Silent).
/// </summary>
public sealed partial class ChatPane : Grid
{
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

    private const string TodoPostpone = """
        (이건 상대가 친 말이 아니라 위젯이 끼워 넣은 안내야. 이 괄호 안 얘기는 절대 입 밖에 내지 마.)
        상대가 오늘 하기로 한 일을 방금 내일로 미뤘어: {할일}
        지금까지 나눈 얘기는 그대로 기억한 채로, 이걸 콕 집어서 혼내줘.
        왜 미뤘냐고 따지고, 내일은 진짜 꼭 하라고 다짐을 받아. 밀려 있던 걸 또 미룬 거면 더 단단히.
        """;

    private const string Feeling = """
        (이건 상대가 친 말이 아니라 위젯이 끼워 넣은 안내야. 이 괄호 안 얘기는 절대 입 밖에 내지 마.)
        상대가 너한테 비밀 쪽지를 한 장 달래. 지금 네가 상대한테 품고 있는 마음을 솔직하게 적어줘.
        지금 네 호감도는 {호감도} 야. 숫자는 적지 말고, 그 마음의 온도 그대로 —
        좋으면 수줍게든 대놓고든 좋다고, 서운하거나 얄미우면 그것도 숨기지 말고.
        방금까지 나눈 얘기와 그동안 있었던 일을 짚어서, 이 사람한테만 쓰는 쪽지처럼.
        """;

    private const string CallOutGuide = """
        (이건 상대가 친 말이 아니라 위젯이 끼워 넣은 안내야. 이 괄호 안 얘기는 절대 입 밖에 내지 마.)
        하던 얘기와는 상관없이, {이름}로서 지금 네 머릿속에 있는 걸 먼저 꺼내서 말을 걸어줘 —
        오늘 있었던 일, 요즘 빠져 있는 것, 문득 든 생각이나 기분, 친구들이나 가족 얘기 같은 거.
        시켜서 하는 말 말고 네가 하고 싶어서 꺼내는 말처럼, 네 감정과 생각을 담아서.
        상대한테 질문부터 던지지는 말고, 네 얘기로 시작해.
        """;

    private const string Common = "공통";
    private const string CutOff = "답 못 한 채 끊김";
    private const string ReadNoReply = "읽고 답 없음";
    private const string UnreadSection = "안 읽음";
    private static readonly string[] sections = { Common, CutOff, ReadNoReply, UnreadSection };

    private const int WindowLines = 8;
    private const int FoldTurns = 8;
    private const int FoldMax = 30;
    private const int MemoLines = 12;
    private const int MaxBubbles = 3;

    public const int DefaultTypingMsPerByte = 150;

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

    private static readonly Thickness Pad = new(20, 16, 20, 16);
    private const double MascotGap = 24;
    private const double SideWidth = 225;
    private const double SideGap = 16;

    /// <summary>그림이 좁거나 없어도 오른쪽 탭이 읽히게 비워두는 가장 좁은 폭</summary>
    public const double SideMinWidth = 170;

    private const int StatusMax = 40;
    private const int StatusRecent = 10;

    private const string StatusAsk = """
        메신저 프로필에 걸어둘 상태 메시지를 새로 써줘.
        - 네 성격과 말투 그대로, 요즘 기분이나 하고 있는 일을 혼잣말처럼 한 줄로.
        - 20자 안쪽으로 짧게.
        - 따옴표나 설명 없이 상태 메시지 글만 답해.

        """;

    private static readonly CultureInfo korean = CultureInfo.GetCultureInfo("ko-KR");

    private const double BreakSilenceAtOnce = 0.10;
    private const double BreakSilencePerHour = 0.02;
    private const long HourMs = 60 * 60 * 1000L;

    private static readonly string[] afterClear =
    {
        "저기… 있어?",
        "음… 뭐 하고 있어?",
        "심심한데\n말 좀 걸어주지~",
        "갑자기 조용해졌네",
        "혹시 바빠?",
        "나 여기 있어!",
        "오늘 하루는 어땠어?",
        "그냥…\n괜히 말 걸어봤어 ㅎㅎ",
        "있잖아\n나 좀 심심해",
        "아직 거기 있지?",
    };

    private const double AttachThumb = 56;
    private const int ReplyHintChars = 30;
    private const double SwipeReply = 50;
    private const double SwipeMax = 80;
    private const string PromptTail = "한테 말 걸기";
    private const long NudgeAfterMs = 5 * 60 * 60 * 1000L;
    private const long FocusBounceMs = 2000;

    private readonly ILlmClient llm;
    private readonly ChatProfile profile;
    private readonly BasePrompt basePrompt;
    private readonly ChatHistory store;
    private readonly ChatArchive archive;
    private readonly ChatStatus status;
    private bool writingStatus;
    private readonly WorkingMemory memory;
    private readonly ChatPrompt prompt;
    private readonly Presence presence;
    private readonly Affection affection;
    private readonly Action onExit;
    private readonly Action<int> onUnread;

    /// <summary>전체화면에서 Esc — 풀었으면 true</summary>
    public Func<bool> OnEscFull { get; set; } = () => false;

    private readonly FxBorderPane body = new();
    private readonly FxVBox log = new(8);
    private readonly FxScroll scroll;
    private readonly Dictionary<ChatHistory.Line, FrameworkElement> rows = new();
    private readonly FxTextField input = new("", "chat-input", "chat-input-attach");
    private readonly ChatSide side;
    private double sideColumn = -1;
    private double sideEdge;
    private double sideBelow;
    private readonly ColumnDefinition leftColumn = new() { Width = new GridLength(0) };
    private readonly ColumnDefinition rightColumn = new() { Width = new GridLength(0) };

    private readonly FxLabel title = new("", "chat-title");
    private readonly FxComboBox<ChatProfile> partnerPicker = new("goal-picker");
    private readonly FxLabel likingLabel = new("", "chat-liking");
    private bool showLiking = true;
    private IReadOnlyList<string>? likingEmojis;
    private bool proactive = true;
    private bool useNotes = true;
    private bool noteSingleClick;
    private bool typingDelay = true;
    private int typingMsPerByte = DefaultTypingMsPerByte;

    private readonly FxLabel replyLabel = new("", "chat-reply-bar-text");
    private readonly FxHBox replyBar = new(6);
    private readonly Image attachedView = new() { Height = AttachThumb, MaxWidth = AttachThumb * 2, Stretch = Stretch.Uniform };
    private readonly FxHBox attachBar = new(8);
    private string? attached;
    private ChatHistory.Line? replyTo;
    private ChatHistory.Line? editing;

    private readonly List<ChatHistory.Line> lines = new();
    private string memo = "";
    private string customName = "";
    private bool retired;
    private string customPersona = "";
    private string customNudge = "";
    private string customTodo = "";
    private string customPraise = "";
    private string customGreeting = "";
    private int liking;
    private long foldedUpTo;
    private bool folding;
    private bool asking;
    private FrameworkElement? waitingRow;
    private bool pending;
    private bool queued;
    private ChatHistory.Line? quoteNext;
    private WebPicture.Found? pictureNext;
    private readonly HashSet<string> sentPictures = new();
    private bool greeted;
    private int unread;
    private int era;
    private long readAt;
    private long focusAt;
    private long prevFocusAt;
    private long talkedAt;
    private long nudgedAt;
    private string todoNaggedOn = "";
    private long clearedAt;
    private long silenceRolledTo;
    private bool silenceCaughtUp;
    private readonly DispatcherTimer silenceClock = new() { Interval = TimeSpan.FromMinutes(1) };
    private Func<List<TodoLine>> todoItems = () => new List<TodoLine>();
    private Action<string> onMadoka = _ => { };
    private long blurAt;
    private string lastText = "";
    /// <summary>말풍선 폭 — 대화 칸 폭의 70%. 대화 칸 폭이 바뀌면 그려둔 말풍선들도 따라간다</summary>
    private readonly List<FrameworkElement> sized = new();

    /// <summary>오늘 할 일 하나. Content 는 적은 글 그대로, Line 은 상대한테 보여줄 한 줄</summary>
    public sealed record TodoLine(string Content, string Line);

    public ChatPane(ILlmClient llm, ChatProfile profile, BasePrompt basePrompt, Action onExit, Action<int> onUnread)
    {
        this.llm = llm;
        this.profile = profile;
        this.basePrompt = basePrompt;
        store = new ChatHistory(profile.PathOf("chat.json"));
        archive = new ChatArchive(profile.PathOf(ChatProfile.ArchiveDir));
        memory = new WorkingMemory(profile.PathOf("memo.json"));
        prompt = new ChatPrompt(profile.PathOf("prompt.json"));
        presence = new Presence(profile.PathOf("presence.json"));
        status = new ChatStatus(profile.PathOf("status.json"));
        affection = new Affection(profile.PathOf("affection.json"));
        this.onExit = onExit;
        this.onUnread = onUnread;
        side = new ChatSide(this);
        silenceClock.Tick += (_, _) =>
        {
            if (silenceCaughtUp)
                RollSilence();
        };
        silenceClock.Start();
        EmojiPicker.SetUsed(UsedEmojis);

        var hint = new FxLabel("Esc / ← 로 나가기", "chat-hint");
        likingLabel.Cursor = Cursors.Hand;
        likingLabel.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2)
                return;
            e.Handled = true;
            AffectionDialog.Show(Window.GetWindow(this), liking, affection.History, likingEmojis, ReasonRevealed, JumpTo);
        };
        partnerPicker.Focusable = false;
        partnerPicker.Visibility = Visibility.Collapsed;
        var header = new FxHBox(10, title, likingLabel, hint, FxRegion.Spacer(), partnerPicker) { Alignment = Pos.CenterLeft, Padding = new Thickness(0, 0, 0, 8) };

        log.Padding = new Thickness(6, 4, 6, 4);
        scroll = new FxScroll(log, "chat-scroll") { FitToWidth = true };
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.VerticalOffset <= 0 && e.VerticalChange < 0)
                DrawOlder();
        };
        scroll.SizeChanged += (_, _) =>
        {
            foreach (var bubble in sized)
                bubble.MaxWidth = BubbleMax;
        };

        // 입력칸 오른쪽 끝에 얹은 이모지 단추 — 판을 띄워두고 여러 개 골라 넣을 수 있다
        var emojiButton = new FxButton("🙂", "chat-emoji-button") { Focusable = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        emojiButton.Click += () => EmojiPicker.Show(emojiButton, false, emoji =>
        {
            input.SelectedText = emoji;
            input.CaretIndex = input.SelectionStart + input.SelectionLength;
            input.SelectionLength = 0;
            input.Focus();
        });
        var imageButton = new FxButton("📎", "chat-emoji-button") { Focusable = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 36, 0) };
        imageButton.Click += ChooseImage;
        var inputBox = new Grid();
        inputBox.Children.Add(input);
        inputBox.Children.Add(imageButton);
        inputBox.Children.Add(emojiButton);
        var inputRow = new Border { Child = inputBox, Padding = new Thickness(0, 10, 0, 0) };

        replyLabel.Cursor = Cursors.Hand;
        replyLabel.MaxWidth = double.MaxValue;
        FxBox.SetGrow(replyLabel, true);
        replyLabel.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            JumpToOrigin(replyTo ?? editing);
        };
        var cancelReply = new FxButton("✕", "chat-reply-cancel") { Focusable = false };
        cancelReply.Click += CancelReply;
        replyBar.Add(replyLabel, cancelReply);
        Css.Add(replyBar, "chat-reply-bar");
        replyBar.Alignment = Pos.CenterLeft;
        ShowReplyBar(false);

        RenderOptions.SetBitmapScalingMode(attachedView, BitmapScalingMode.HighQuality);
        var cancelAttach = new FxButton("✕", "chat-reply-cancel") { Focusable = false };
        cancelAttach.Click += DropAttached;
        attachBar.Add(attachedView, FxRegion.Spacer(), cancelAttach);
        Css.Add(attachBar, "chat-reply-bar");
        attachBar.Alignment = Pos.CenterLeft;
        ShowAttached(null);
        var bottom = new FxVBox(replyBar, attachBar, inputRow);

        // 탐색기나 브라우저에서 끌어다 놓은 그림
        AllowDrop = true;
        Background = Brushes.Transparent;
        DragOver += (_, e) =>
        {
            e.Effects = HoldsImage(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (ImageIn(e.Data) is { } dropped)
                Attach(dropped);
            e.Handled = true;
        };

        body.Top = header;
        body.Center = scroll;
        body.Bottom = bottom;
        body.Padding = Pad;

        ColumnDefinitions.Add(leftColumn);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(rightColumn);
        SetColumn(body, 1);
        Children.Add(body);
        Children.Add(side);
        PlaceSide();

        // Esc 는 수다 화면 통째로 받는다 — 포커스가 입력칸을 떠나 있어도 나가지게
        PreviewKeyDown += HandleExit;
        input.PreviewKeyDown += HandleKey;
        // 끝에 \ 를 치면 Enter 없이 그 자리에서 말풍선을 끊어 올린다 — 상대는 안 부른다
        input.TextChanged += (_, _) =>
        {
            var was = lastText;
            var now = input.Text;
            lastText = now;
            if (editing == null && now == was + "\\" && BreaksNow(now))
                Dispatcher.BeginInvoke(Send, DispatcherPriority.Input);
        };
        // 포커스를 받으면 못 보낸 말을 다시 던지거나 먼저 말을 걸고, 화면을 떠나며 잃으면 읽은 때로 찍는다
        input.GotKeyboardFocus += (_, _) => OnFocus();
        input.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (LeftScreen())
                MarkRead();
        }, DispatcherPriority.Background);

        Restore();
    }

    private void Restore()
    {
        lines.AddRange(store.Load());
        var saved = memory.Load();
        memo = saved.Memo;
        foldedUpTo = saved.FoldedUpTo;
        var written = prompt.Load();
        customName = written.Name.Trim();
        customPersona = written.Persona;
        customNudge = written.Nudge;
        customTodo = written.Todo;
        customPraise = written.Praise;
        customGreeting = written.Greeting;

        var seen = presence.Load();
        readAt = seen.ReadAt;
        focusAt = seen.FocusAt;
        prevFocusAt = focusAt;
        talkedAt = seen.TalkedAt;
        nudgedAt = seen.NudgedAt;
        todoNaggedOn = seen.TodoNaggedOn ?? "";
        clearedAt = seen.ClearedAt;
        silenceRolledTo = seen.SilenceRolledTo;
        liking = affection.Load();
        ShowLikingLabel();
        ShowName();

        greeted = lines.Count > 0 || clearedAt > 0;
        Render();
    }

    // ── 자리 ──

    /// <summary>
    /// 상대가 서 있는 오른쪽 세로줄을 통째로 비워둔다 (그림 너비 + 띄운 거리). 비운 세로줄의 그림 위쪽에 오른쪽 탭이 선다.
    /// column 이 0 이면 전체화면이라 탭은 대화 칸 바로 오른쪽에 선다.
    /// </summary>
    public void ReserveRight(double column, double edge, double below)
    {
        sideColumn = Math.Max(0, column);
        sideEdge = edge;
        sideBelow = below;
        body.Padding = new Thickness(Pad.Left, Pad.Top, sideColumn + MascotGap, Pad.Bottom);
        PlaceSide();
    }

    /// <summary>전체화면 수다에서 대화 칸 폭 (창에서 보던 너비). 무한이면 꽉 채운다</summary>
    public void SetChatWidth(double width)
    {
        body.MaxWidth = width;
        PlaceSide();
    }

    private void PlaceSide()
    {
        var floating = sideColumn == 0 && !double.IsInfinity(body.MaxWidth);
        leftColumn.Width = new GridLength(floating ? SideWidth + SideGap : 0);
        rightColumn.Width = new GridLength(floating ? SideWidth + SideGap : 0);
        if (floating)
        {
            SetColumn(side, 2);
            side.Width = SideWidth;
            side.HorizontalAlignment = HorizontalAlignment.Left;
            side.Margin = new Thickness(0, Pad.Top, 0, Pad.Bottom);
        }
        else
        {
            SetColumn(side, 1);
            var column = Math.Max(0, sideColumn);
            side.Width = Math.Max(0, column - sideEdge);
            side.HorizontalAlignment = HorizontalAlignment.Right;
            side.Margin = new Thickness(0, Pad.Top, sideEdge, sideBelow);
            side.Visibility = column > 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        side.Visibility = Visibility.Visible;
    }

    public FxTextField Input => input;

    /// <summary>입력칸으로 포커스 — 이미 쥐고 있으면 포커스를 받은 것처럼 한 번 돈다 (Java 판 Ime.focus 가 뗐다 붙이는 것과 같게)</summary>
    public void FocusInput() => Dispatcher.BeginInvoke(() =>
    {
        if (input.IsKeyboardFocused)
        {
            OnFocus();
            return;
        }
        input.Focus();
        Keyboard.Focus(input);
    }, DispatcherPriority.Input);

    /// <summary>위젯 창 포커스가 들어오고 나갈 때마다 Main 이 부른다 — 수다 화면에 안 들어와 있어도</summary>
    public void WidgetFocused(bool focused)
    {
        var now = Days.NowMs();
        if (!focused)
        {
            blurAt = now;
            return;
        }
        if (blurAt > 0 && now - blurAt < FocusBounceMs)
            return;

        prevFocusAt = focusAt;
        focusAt = now;
        SavePresence();

        silenceCaughtUp = true;
        RollSilence();

        if (!Reading)
            MaybeNudge();
    }

    private void MarkRead()
    {
        readAt = Days.NowMs();
        SavePresence();
    }

    private bool LeftScreen()
    {
        var window = Window.GetWindow(this);
        return window == null || !window.IsActive || !window.IsVisible;
    }

    private bool ReadAll() => lines.Count == 0 || readAt >= lines[^1].At;

    internal ChatArchive Archive => archive;

    internal List<ChatHistory.Line> Lines => lines;

    public void RefreshMembers() => side.RefreshMembers();

    internal string StatusText => status.Text;

    internal void OpenArchive(List<ChatArchive.Entry> entries, ChatArchive.Entry entry)
    {
        ChatArchiveDialog.Show(Window.GetWindow(this), entries, entry, Nickname, NoteSingleClick, LikingEmojis, ReasonRevealed);
        FocusInput();
    }

    private async void MaybeRewriteStatus()
    {
        var now = Days.NowMs();
        if (writingStatus || !llm.IsReady || !status.Roll(now))
            return;
        var persona = StatusPersona();
        var ask = BuildStatusAsk();
        writingStatus = true;
        try
        {
            var raw = await Task.Run(() => llm.Chat(persona, new[] { new LlmMessage(true, ask) }, LlmMode.Fast));
            var written = StatusLine(raw);
            if (written.Length == 0)
                return;
            status.Write(written, Days.NowMs());
            side.RefreshMembers();
        }
        catch (Exception)
        {
        }
        finally
        {
            writingStatus = false;
        }
    }

    private string StatusPersona()
    {
        var known = WorkingMemory.Plain(memo, Today());
        var persona = Fill(Prompt).Trim();
        return string.IsNullOrWhiteSpace(known) ? persona : persona + "\n\n[기억해 둔 것]\n" + known;
    }

    private string BuildStatusAsk()
    {
        var sb = new StringBuilder(StatusAsk);
        if (!string.IsNullOrWhiteSpace(status.Text))
            sb.Append("\n지금 상태 메시지 (이것과는 다르게 써): ").Append(status.Text).Append('\n');
        var recent = new List<string>();
        for (var i = lines.Count - 1; i >= 0 && recent.Count < StatusRecent; i--)
        {
            var line = lines[i];
            if (!line.Hidden && !line.Note)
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

    /// <summary>상대 그림을 눌러서 이 화면으로 들어올 때</summary>
    public void Enter()
    {
        SetUnread(0);
        side.Reset();
        MaybeRewriteStatus();
        ChatAvatar.Refresh(profile, side.RefreshMembers);
        if (!greeted)
        {
            greeted = true;
            AddLine(Fill(Greeting), false);
        }
        ScrollToBottom();
        FocusInput();
    }

    /// <summary>
    /// 상대랑 나눈 얘기를 통째로 지운다. 접어둔 기억 · 호감도 값은 남기고, 오르내린 기록만 대화와 같이 비운다.
    /// keep 이면 지운 대화를 ChatArchive 에 한 파일로 남긴다.
    /// </summary>
    public void ClearChat(bool keep)
    {
        era++;
        if (keep)
            archive.Save(lines, affection.SnapshotOf(liking));
        else
            foreach (var line in lines)
                ChatImage.Delete(line.Image);
        lines.Clear();
        store.Save(lines);
        affection.ClearHistory(liking);

        asking = false;
        HideWaiting();
        folding = false;
        pending = false;
        queued = false;
        CancelReply();
        side.Refresh();
        SetUnread(0);
        greeted = true;
        clearedAt = Days.NowMs();
        silenceRolledTo = clearedAt;
        SavePresence();
        Render();

        if (proactive)
        {
            BreakSilence();
            return;
        }
        if (Random.Shared.NextDouble() < BreakSilenceAtOnce)
        {
            var startedIn = era;
            After(2000, () =>
            {
                if (startedIn == era)
                    BreakSilence();
            });
        }
    }

    private bool Silent => clearedAt > 0 && lines.Count == 0;

    private void RollSilence()
    {
        if (!Silent)
            return;
        var hours = (Days.NowMs() - silenceRolledTo) / HourMs;
        if (hours <= 0)
            return;
        silenceRolledTo += hours * HourMs;
        SavePresence();
        var chance = 1 - Math.Pow(1 - BreakSilencePerHour, hours);
        if (Random.Shared.NextDouble() < chance)
            BreakSilence();
    }

    private void BreakSilence()
    {
        if (asking || !Silent)
            return;
        var pick = afterClear[Random.Shared.Next(afterClear.Length)];
        asking = true;
        Say(Split(pick), 0, era, 0, false, Days.NowMs());
    }

    private void SavePresence() => presence.Save(readAt, focusAt, talkedAt, nudgedAt, todoNaggedOn, clearedAt, silenceRolledTo);

    // ── 호감도 · 이름 · 프롬프트 ──

    public int Liking => liking;

    public void ResetLiking()
    {
        liking = 0;
        affection.Reset();
        ShowLikingLabel();
    }

    public void SetLikingDisplay(bool show, IReadOnlyList<string>? emojis)
    {
        showLiking = show;
        likingEmojis = emojis;
        ShowLikingLabel();
    }

    public void SetNoteOptions(bool use, bool singleClick)
    {
        useNotes = use;
        noteSingleClick = singleClick;
        Render();
    }

    public void SetTypingDelay(bool on, int msPerByte)
    {
        typingDelay = on;
        typingMsPerByte = Math.Max(0, msPerByte);
    }

    public IReadOnlyList<string>? LikingEmojis => likingEmojis;

    public bool NoteSingleClick => noteSingleClick;

    public Func<Affection.Change, bool> ReasonRevealed => affection.Revealed(proactive);

    /// <summary>호감도와 기억을 파일에서 다시 읽는다 — 파트너를 바꿔 저장하면 이 화면 밖에서 고쳐 쓰니까</summary>
    public void ReloadLiking()
    {
        memo = memory.Load().Memo;
        liking = affection.Load();
        ShowLikingLabel();
    }

    private void ShowLikingLabel()
    {
        likingLabel.Text = Affection.Emoji(liking, likingEmojis) + " " + liking;
        likingLabel.Visibility = showLiking ? Visibility.Visible : Visibility.Collapsed;
    }

    public ChatProfile Profile => profile;

    public string Nickname => string.IsNullOrWhiteSpace(customName) ? profile.DefaultName : customName;

    public void SetName(string? text)
    {
        var trimmed = text?.Trim() ?? "";
        customName = trimmed == profile.DefaultName ? "" : trimmed;
        SavePromptFile();
        ShowName();
    }

    private void ShowName()
    {
        title.Text = Nickname;
        input.PromptText = Nickname + PromptTail;
    }

    private string Fill(string text) => text.Replace("{이름}", Nickname);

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

    public void SetProactive(bool on) => proactive = on;

    /// <summary>머리말 오른쪽에 상대 고르기 목록을 띄운다. 파트너(main)는 ♥. onPick 이 null 이면 숨긴다</summary>
    public void SetPartnerPicker(ChatProfile? main, Action<ChatProfile>? onPick)
    {
        partnerPicker.Visibility = onPick != null ? Visibility.Visible : Visibility.Collapsed;
        pickerHandler = null;
        if (onPick == null)
            return;
        string Label(ChatProfile item) => (item == profile ? Nickname : item.DisplayName) + (item == main ? " ♥" : "");
        partnerPicker.CellFactory = (cell, item) => cell.Text = Label(item);
        partnerPicker.ButtonCellFactory = (cell, item) => cell.Text = item == null ? "" : Label(item);
        partnerPicker.SetItems(ChatProfile.All);
        partnerPicker.Value = profile;
        pickerHandler = onPick;
        if (!pickerHooked)
        {
            pickerHooked = true;
            partnerPicker.ValueChanged += picked =>
            {
                if (picked != null && picked != profile)
                    pickerHandler?.Invoke(picked);
            };
        }
    }

    private Action<ChatProfile>? pickerHandler;
    private bool pickerHooked;

    /// <summary>딴 상대로 갈아끼워질 때. 기다리던 답 · 말풍선은 버리고 배지 · 알림은 안 건드린다</summary>
    public void Retire()
    {
        if (Reading)
            MarkRead();
        retired = true;
        era++;
        silenceClock.Stop();
        asking = false;
        HideWaiting();
        folding = false;
        queued = false;
    }

    public void SetTodoSource(Func<List<TodoLine>>? source) => todoItems = source ?? (() => new List<TodoLine>());

    public void SetOnMadoka(Action<string> listener) => onMadoka = listener;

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

    // ── 키 ──

    /// <summary>수다 화면을 접고 기본 화면으로. 나가는 자리에서 직접 읽은 때로 찍는다</summary>
    public void Exit()
    {
        MarkRead();
        onExit();
    }

    private void HandleExit(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        e.Handled = true;
        if (replyTo != null || editing != null)
        {
            CancelReply();
            return;
        }
        if (attached != null)
        {
            DropAttached();
            return;
        }
        if (!OnEscFull())
            Exit();
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter)
        {
            // 한글 조합 중 Enter — 조합이 들어간 뒤에 보낸다
            Dispatcher.BeginInvoke(Send, DispatcherPriority.Input);
            return;
        }
        if (key == Key.Enter)
        {
            e.Handled = true;
            Send();
            return;
        }
        // 복사해둔 게 그림이면 입력칸에 글로 넣는 대신 사진으로 올린다
        if (key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && editing == null)
        {
            if (ImageIn(Clipboard.GetDataObject()) is { } copied)
            {
                e.Handled = true;
                Attach(copied);
            }
            return;
        }
        // 빈 입력칸에서 맨손 ← (글자가 있으면 Alt+←) : 기본 화면으로
        if (key == Key.Left && (alt || input.Text.Length == 0))
        {
            e.Handled = true;
            Exit();
        }
    }

    // ── 보내기 ──

    /// <summary>
    /// 친 걸 말풍선으로 올리고 상대한테 넘긴다. \ 는 말풍선 끊기, \\ 는 \ 글자. 끝이 \ 면 말풍선만 올리고 상대는 안 부른다.
    /// \ 하나만 보내면 상대가 먼저 말을 걸고 (CallOut), \\ 만 보내면 마음을 쪽지로 보낸다 (Confess).
    /// 맨 앞이 \ 면 내 말이 비밀 쪽지 한 장으로 접혀 올라간다. 상대가 말하는 중에 보낸 말은 다 말한 뒤에 답한다 (queued).
    /// </summary>
    private void Send()
    {
        if (editing != null)
        {
            FinishEdit();
            return;
        }
        var raw = input.Text.TrimEnd();
        var picture = attached != null;
        if (!picture && asking && (raw.Trim() == "\\" || raw.Trim() == "\\\\"))
            return;
        if (!picture && raw.Trim() == "\\")
        {
            ClearInput();
            CallOut();
            return;
        }
        if (!picture && raw.Trim() == "\\\\")
        {
            ClearInput();
            Confess();
            return;
        }
        var note = useNotes && StartsWithNote(raw);
        var pieces = SplitMine(raw);
        if (pieces.Count == 0 && !picture)
            return;

        ClearInput();
        if (picture)
            AddImageLine();
        if (pieces.Count == 0)
        {
        }
        else if (note)
        {
            AddLine(string.Join("\n", pieces), true, Days.NowMs(), true);
        }
        else
        {
            foreach (var piece in pieces)
                AddLine(piece, true);
        }
        if (EndsWithBreak(raw))
            return;
        if (asking)
        {
            queued = true;
            return;
        }
        pending = true;
        Ask();
    }

    private void ClearInput()
    {
        lastText = "";
        input.Clear();
    }

    private void AddImageLine()
    {
        var path = attached;
        ShowAttached(null);
        AddLine(ChatImage.Text, true, Days.NowMs(), false, path, null);
    }

    /// <summary>건네받은 것에 그림이 들었는지. 글이 같이 든 건 안 집는다 (엑셀 칸 복사 같은 것)</summary>
    private static bool HoldsImage(IDataObject? data)
    {
        if (data == null)
            return false;
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && ChatImage.FirstImage(files) != null)
                return true;
            return !data.GetDataPresent(DataFormats.UnicodeText) && data.GetDataPresent(DataFormats.Bitmap);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>건네받은 것에 든 그림. 없으면 null. 건네받은 건 이 자리를 벗어나면 비니 지금 읽어 들고 간다</summary>
    private static Func<BitmapSource?>? ImageIn(IDataObject? data)
    {
        if (!HoldsImage(data))
            return null;
        if (data!.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && ChatImage.FirstImage(files) is { } file)
            return () => ChatImage.Load(file);
        try
        {
            var image = Clipboard.ContainsImage() ? Clipboard.GetImage() : data.GetData(DataFormats.Bitmap) as BitmapSource;
            if (image == null)
                return null;
            if (image.CanFreeze)
                image.Freeze();
            return () => image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void ChooseImage()
    {
        var chooser = new Microsoft.Win32.OpenFileDialog { Title = "보낼 사진 고르기", Filter = ChatImage.Filter };
        if (chooser.ShowDialog(Window.GetWindow(this)) == true)
        {
            var file = chooser.FileName;
            Attach(() => ChatImage.Load(file));
        }
        FocusInput();
    }

    /// <summary>사진을 줄여 저장하고 입력칸 위에 올려둔다. 이미 올려둔 게 있으면 새 사진으로 갈아끼운다</summary>
    private void Attach(Func<BitmapSource?> source)
    {
        try
        {
            var path = ChatImage.Save(source(), profile.PathOf(ChatImage.Dir));
            ChatImage.Delete(attached);
            ShowAttached(path);
        }
        catch (Exception)
        {
            Toast.Show("이 그림은 못 읽겠어");
        }
    }

    private void DropAttached()
    {
        ChatImage.Delete(attached);
        ShowAttached(null);
    }

    private void ShowAttached(string? path)
    {
        attached = path;
        attachedView.Source = path == null ? null : FxImages.Load(Paths.Resolve(path), (int)(AttachThumb * 2));
        attachBar.Visibility = path != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool BreaksNow(string text)
    {
        var s = text.Trim();
        return EndsWithBreak(text) && s != "\\" && s != "\\\\";
    }

    private static bool StartsWithNote(string raw)
    {
        var s = raw.TrimStart();
        return s.StartsWith('\\') && !s.StartsWith("\\\\");
    }

    private static bool EndsWithBreak(string raw)
    {
        var count = 0;
        for (var i = raw.Length - 1; i >= 0 && raw[i] == '\\'; i--)
            count++;
        return count % 2 == 1;
    }

    private static List<string> SplitMine(string raw)
    {
        var pieces = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c != '\\')
                current.Append(c);
            else if (i + 1 < raw.Length && raw[i + 1] == '\\')
            {
                current.Append('\\');
                i++;
            }
            else
                AddPiece(pieces, current);
        }
        AddPiece(pieces, current);
        return pieces;
    }

    private static void AddPiece(List<string> pieces, StringBuilder current)
    {
        var trimmed = current.ToString().Trim();
        if (trimmed.Length > 0)
            pieces.Add(trimmed);
        current.Clear();
    }

    /// <summary>입력칸이 포커스를 받을 때마다 — 못 보낸 내 말이 먼저, 없으면 뜸했는지 본다</summary>
    private void OnFocus()
    {
        if (pending)
        {
            RetryPending();
            return;
        }
        // 창이 포커스를 받는 자리에선 입력칸이 창보다 먼저 불릴 때가 있다 — 한 박자 미룬다
        Dispatcher.BeginInvoke(MaybeNudge, DispatcherPriority.Background);
    }

    private void RetryPending()
    {
        if (pending && !asking)
            Ask();
    }

    /// <summary>최근 몇 줄과 접어둔 기억을 넘기고 답을 기다린다. 끼어든 말이 있으면 첫 말풍선을 그 말에 대한 답장으로</summary>
    private void Ask()
    {
        if (lines.Count == 0 || DescribeFirst())
            return;
        ChatHistory.Line? target = null;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].Mine)
            {
                if (i < lines.Count - 1)
                    target = lines[i];
                break;
            }
        }
        Request(Recent(), 0, false, null, target, WebPicture.Asked(Unanswered(), RecentTalk()), false);
    }

    private const int PictureTalkLines = 16;

    private string RecentTalk()
    {
        var sb = new StringBuilder();
        foreach (var line in lines.Skip(Math.Max(0, lines.Count - PictureTalkLines)))
            sb.Append(line.Text).Append('\n');
        return sb.ToString();
    }

    private string Unanswered()
    {
        var sb = new StringBuilder();
        for (var i = lines.Count - 1; i >= 0 && lines[i].Mine; i--)
        {
            if (lines[i].Image == null)
                sb.Insert(0, lines[i].Text + " ");
        }
        return sb.ToString();
    }

    /// <summary>아직 안 읽은 사진이 있으면 그것부터 읽히고 true. 다 읽으면 Ask 로 돌아와 답을 받는다</summary>
    private bool DescribeFirst()
    {
        var target = lines.FirstOrDefault(l => l.Image != null && l.Caption == null);
        if (target == null || asking || !llm.IsReady)
            return false;
        var startedIn = era;
        asking = true;
        Describe(target, startedIn);
        return true;
    }

    private async void Describe(ChatHistory.Line line, int startedIn)
    {
        string caption;
        try
        {
            var file = Paths.Resolve(line.Image);
            caption = await Task.Run(() => File.Exists(file) ? llm.DescribeImage(File.ReadAllBytes(file)) : "");
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[chat] 사진 읽기 실패: " + e.Message);
            if (startedIn == era)
                SettleQueued();
            return;
        }
        if (startedIn != era)
            return;
        line.Caption = caption.Trim();
        store.Save(lines);
        asking = false;
        queued = false;
        Ask();
    }

    private void Request(List<LlmMessage> snapshot, long earlierMs, bool asNote, Action? onAnswered) =>
        Request(snapshot, earlierMs, asNote, onAnswered, null, false, true);

    /// <summary>
    /// 상대한테 넘기고 답을 말풍선으로 올리는 자리 — 내 말에 답하는 것도, 먼저 거는 것도 여기로 모인다.
    /// earlierMs 만큼 말풍선 시각을 앞당긴다 (Backdate). onAnswered 는 답이 실제로 왔을 때만.
    /// asNote 면 답 전체를 비밀 쪽지 한 장으로. picture 면 이번 턴에만 사진 보내는 법을 일러준다.
    /// cued 면 끝에 붙은 건 위젯이 끼워 넣은 안내라 할 일 목록을 안 찾는다.
    /// </summary>
    private async void Request(List<LlmMessage> snapshot, long earlierMs, bool asNote, Action? onAnswered,
        ChatHistory.Line? quote, bool picture, bool cued)
    {
        if (asking || snapshot.Count == 0 || !llm.IsReady)
            return;

        var saidAt = Days.NowMs() - earlierMs;
        var known = cued ? Persona() : WithStatus(WithTodos(Persona(), snapshot), snapshot);
        var persona = WebPicture.WithGuide(WithNotes(WithNow(WithAffection(known, snapshot), saidAt), asNote), picture, profile);
        var pictureDir = profile.PathOf(ChatImage.Dir);
        var startedIn = era;
        asking = true;
        ShowWaiting();

        WebPicture.Reply answer;
        try
        {
            answer = await Task.Run(() =>
            {
                var raw = llm.Chat(persona, snapshot, LlmMode.Fast, true);
                var wanted = picture || WebPicture.Faked(raw);
                lock (sentPictures)
                    return WebPicture.Resolve(raw, wanted && !AffectionDrops(raw), pictureDir, sentPictures, profile);
            });
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[chat] 답 실패: " + e.Message);
            if (startedIn == era)
                SettleQueued();
            return;
        }

        if (startedIn != era)
        {
            if (answer.Picture != null)
                ChatImage.Delete(answer.Picture.Path);
            return;
        }
        var at = Days.NowMs() - earlierMs;
        var reply = TakeAffection(answer.Text, at);
        var marked = useNotes ? NoteIn(reply) : null;
        var bubbles = Split(marked ?? UnwrapNotes(reply));
        if (bubbles.Count == 0 && answer.Picture != null)
            bubbles.Add(answer.Picture.Caption);
        if (answer.Missed)
            bubbles.Add(WebPicture.Missed);
        if (bubbles.Count == 0)
        {
            SettleQueued();
            return;
        }
        pending = false;
        onAnswered?.Invoke();
        foreach (var line in lines)
            if (line.Mine && line.Note)
                line.Opened = true;
        var note = useNotes && (asNote || marked != null);
        if (note)
            bubbles = new List<string> { string.Join("\n", bubbles) };
        if (quote != null && lines.Contains(quote))
            quoteNext = quote;
        pictureNext = answer.Picture;
        Say(bubbles, 0, startedIn, earlierMs, note, at);
    }

    private void SettleQueued()
    {
        asking = false;
        HideWaiting();
        if (queued)
            pending = true;
        queued = false;
    }

    /// <summary>마지막으로 오간 말이 다섯 시간보다 오래됐으면 상대가 먼저 한마디 건넨다 (파트너만, 하루 한 번)</summary>
    private void MaybeNudge()
    {
        if (!proactive || asking || lines.Count == 0 || NudgedToday())
            return;
        var last = lines[^1];
        var idle = Days.NowMs() - Math.Max(last.At, talkedAt);
        if (idle < NudgeAfterMs)
            return;
        DoNudge(last);
    }

    private void DoNudge(ChatHistory.Line last)
    {
        var now = Days.NowMs();
        var read = ReadAll();
        var sentAt = read ? Backdate(last, now) : now;
        // 내 말로 끊긴 자리는 하던 얘기를 안 들려준다 — 맥락 없이 제 얘기를 꺼내게
        var snapshot = last.Mine ? new List<LlmMessage>() : Recent();
        snapshot.Add(new LlmMessage(true, NudgePrompt(sentAt - last.At, last.Mine, read ? sentAt - readAt : -1)));
        Request(snapshot, now - sentAt, useNotes, () =>
        {
            nudgedAt = Days.NowMs();
            SavePresence();
        });
    }

    private void CallOut() => Request(new List<LlmMessage> { new(true, Fill(CallOutGuide.Trim())) }, 0, false, null);

    private void Confess()
    {
        var snapshot = Recent();
        snapshot.Add(new LlmMessage(true, Feeling.Trim().Replace("{호감도}", liking.ToString())));
        Request(snapshot, 0, useNotes, null);
    }

    /// <summary>할 일을 끝내 칭찬할 때 (절반 · 다 끝냄 · 더 적은 것). 다른 답을 기다리는 중이면 건너뛴다</summary>
    public void PraiseTodo(string todo)
    {
        if (!proactive || asking || Silent)
            return;
        var snapshot = Recent();
        snapshot.Add(new LlmMessage(true, Fill(PraiseGuide.Trim()).Replace("{할일}", todo)));
        Request(snapshot, 0, useNotes, null);
    }

    /// <summary>할 일을 내일로 미뤘을 때 비밀 쪽지로 혼낸다</summary>
    public void ScoldPostpone(string todo)
    {
        if (!proactive || asking || Silent)
            return;
        var snapshot = Recent();
        snapshot.Add(new LlmMessage(true, TodoPostpone.Trim().Replace("{할일}", todo)));
        Request(snapshot, 0, true, null);
    }

    /// <summary>전날 못 끝내서 넘어온 할 일을 재촉한다 (하루 한 번)</summary>
    public void RemindTodos(DateOnly? day, List<string> todos)
    {
        if (!proactive || asking || Silent || day == null || todos.Count == 0 || Days.Iso(day.Value) == todoNaggedOn)
            return;
        var list = string.Join("\n", todos.Select(t => "- " + t));
        var snapshot = Recent();
        snapshot.Add(new LlmMessage(true, Fill(TodoGuide.Trim()).Replace("{할일}", list)));
        Request(snapshot, 0, useNotes, () =>
        {
            todoNaggedOn = Days.Iso(day.Value);
            SavePresence();
        });
    }

    private bool NudgedToday() => nudgedAt > 0 && Days.Local(nudgedAt).Date == DateTime.Now.Date;

    /// <summary>먼저 건 말에 찍을 시각 — 내가 지난번에 들른 때와 지금 사이 아무 때나</summary>
    private long Backdate(ChatHistory.Line last, long now)
    {
        var from = Math.Max(last.At, Math.Max(readAt, prevFocusAt)) + 1;
        if (from >= now)
            return now;
        return Random.Shared.NextInt64(from, now);
    }

    private string NudgePrompt(long idleMs, bool lastWasMine, long readAgoMs)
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
        return minutes < 60 ? minutes + "분" : (minutes / 60) + "시간";
    }

    /// <summary>쪼개진 답을 한 덩어리씩 차례로 올린다. 다 올리고 나서야 asking 을 내리고 접기를 돌아본다</summary>
    private void Say(List<string> bubbles, int index, int startedIn, long earlierMs, bool note, long firstAt)
    {
        if (startedIn != era)
            return;

        HideWaiting();
        AddLine(bubbles[index], false, index == 0 ? firstAt : Days.NowMs() - earlierMs, note);

        if (index + 1 >= bubbles.Count)
        {
            if (pictureNext != null)
            {
                var picture = pictureNext;
                pictureNext = null;
                AddLine(ChatImage.Text, false, Days.NowMs() - earlierMs, false, picture.Path, picture.Caption);
                lines[^1].PictureSearch = picture.Search;
                store.Save(lines);
            }
            asking = false;
            if (queued)
            {
                queued = false;
                pending = true;
                Ask();
                return;
            }
            MaybeFold();
            return;
        }

        if (!typingDelay || typingMsPerByte <= 0)
        {
            Say(bubbles, index + 1, startedIn, earlierMs, note, firstAt);
            return;
        }
        ShowWaiting();
        var bytes = Encoding.UTF8.GetByteCount(bubbles[index + 1]);
        After(bytes * typingMsPerByte, () => Say(bubbles, index + 1, startedIn, earlierMs, note, firstAt));
    }

    /// <summary>ms 뒤에 화면 스레드에서 한 번</summary>
    private void After(long ms, Action action)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms)) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    /// <summary>받아온 답을 말풍선 단위로 쪼갠다. 줄바꿈 하나가 말풍선 하나, MaxBubbles 개를 넘으면 마지막에 붙인다</summary>
    private static List<string> Split(string? raw)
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

    private void AddLine(string text, bool mine) => AddLine(text, mine, Days.NowMs(), false);

    private void AddLine(string text, bool mine, long at, bool note) => AddLine(text, mine, at, note, null, null);

    /// <summary>image 가 있으면 사진 한 장을 올리는 줄. caption 이 null 이면 아직 안 읽은 사진</summary>
    private void AddLine(string text, bool mine, long at, bool note, string? image, string? caption)
    {
        var line = new ChatHistory.Line(mine, text, at)
        {
            Note = note,
            Image = image,
            Caption = caption,
            CutIn = mine && asking,
        };
        if (!mine && quoteNext != null)
        {
            line.ReplyAt = quoteNext.At;
            line.ReplyMine = true;
            line.ReplyNote = quoteNext.Note;
            line.ReplyText = quoteNext.Text;
            quoteNext = null;
        }
        if (mine && replyTo != null)
        {
            line.ReplyAt = replyTo.At;
            line.ReplyMine = replyTo.Mine;
            line.ReplyNote = replyTo.Note;
            line.ReplyText = replyTo.Text;
            CancelReply();
        }
        lines.Add(line);
        store.Save(lines);
        talkedAt = Days.NowMs();
        SavePresence();
        Append(line);
        if (image != null || ChatSide.LinksIn(text).Count > 0)
            side.RefreshDrawer();
        if (input.IsKeyboardFocused)
            MarkRead();
        if (!mine && !Reading)
            SetUnread(unread + 1);
        if (!mine && !retired)
            onMadoka(note ? "💌 비밀 쪽지가 왔어" : text);
    }

    /// <summary>지금 이 화면을 보고 있는지 — 기본 화면으로 나가면 창에서 떨어져 나간다</summary>
    private bool Reading => VisualTreeHelper.GetParent(this) != null || Parent != null;

    public int Unread => unread;

    /// <summary>화면이 안 떠 있는 상대의 안 읽은 말 수 — 파일에서 센다</summary>
    public static int UnreadOf(ChatProfile profile)
    {
        var readAt = new Presence(profile.PathOf("presence.json")).Load().ReadAt;
        return new ChatHistory(profile.PathOf("chat.json")).Load().Count(l => !l.Mine && !l.Hidden && l.At > readAt);
    }

    private void SetUnread(int count)
    {
        if (retired || unread == count)
            return;
        unread = count;
        onUnread(unread);
    }

    // ── 기억 ──

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>성격 + 말하는 방식(BasePrompt) + 지금까지 접어둔 기억</summary>
    private string Persona()
    {
        var b = Fill(Prompt).TrimEnd() + "\n\n" + Fill(basePrompt.Text).Trim() + "\n";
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
        if (!asked && picked.Count == 0)
            return b;
        var todos = todoItems().Select(t => t.Line).ToList();
        var list = todos.Count == 0 ? "(오늘은 적어둔 할 일이 없어.)" : string.Join("\n", todos);
        var output = b.TrimEnd() + "\n" + """

            [오늘 할 일]
            상대가 위젯에 적어둔 오늘 할 일이야. 할 일 얘기가 나오면 이걸 보고 답해.
            [x] 는 끝낸 것, [ ] 는 아직 안 한 것이야.

            """ + list;
        if (picked.Count == 0)
            return output;
        return output.TrimEnd() + "\n" + """

            [방금 꺼낸 할 일]
            상대가 방금 한 말이 오늘 할 일 중 이것 얘기 같아:

            """ + string.Join("\n", picked) + """

            오늘 할 일에 적어둔 거라는 걸 네가 알아챈 티를 자연스럽게 내줘 —
            아직 안 했으면 응원하거나 살짝 챙기고, 이미 끝냈으면 그걸 알아봐줘.
            목록을 줄줄 읊거나 다른 할 일까지 끌어오지는 마. 엉뚱한 얘기 같으면 모른 척 넘어가.

            """;
    }

    private string WithStatus(string b, List<LlmMessage> snapshot)
    {
        if (!MentionsStatus(snapshot))
            return b;
        return b.TrimEnd() + "\n" + """

            [상태 메시지]
            메신저 프로필에 걸려 있는 상태 메시지야. 상태 메시지 얘기가 나오면 이걸 보고 답해.

            """ + "네 상태 메시지: " + StatusOrNone(status.Text) + "\n"
            + "상대 상태 메시지: " + StatusOrNone(Settings.Load().MyStatus) + "\n";
    }

    private static string StatusOrNone(string? text) => string.IsNullOrWhiteSpace(text) ? "(아직 없어)" : text;

    private List<string> PickedTodos(List<LlmMessage> snapshot)
    {
        var said = LastSaid(snapshot);
        var picked = new List<string>();
        if (said.Length == 0)
            return picked;
        foreach (var todo in todoItems())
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

    /// <summary>답 끝에 몰래 다는 호감도 표시 — [[호감도:+1|헤헤 고마워!]]</summary>
    [GeneratedRegex(@"\[\[\s*호감도\s*[:：]?\s*([+-]?)\s*(\d{1,9})\s*(?:[|｜]([^\]]*))?\]\]")]
    private static partial Regex AffectionMark();

    private const int AffectionReasonMax = 40;

    private string? TakeAffection(string? raw, long at)
    {
        if (raw == null)
            return null;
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
        if (!found)
            return raw;
        var before = liking;
        liking += delta;
        if (liking != before)
        {
            if (reason.Length > AffectionReasonMax)
                reason = reason[..AffectionReasonMax] + "…";
            affection.ChangeTo(liking, liking - before, reason, at);
            ShowLikingLabel();
            if (liking - before >= HeartStep)
                HeartLastMine();
        }
        return AffectionMark().Replace(raw, "").Trim();
    }

    internal static bool AffectionDrops(string? raw)
    {
        if (raw == null)
            return false;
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
                store.Save(lines);
                Render();
            }
            return;
        }
    }

    private string WithAffection(string b, List<LlmMessage> snapshot)
    {
        var output = b.TrimEnd() + "\n" + """

            [호감도]
            답 맨 끝 줄에 이번 대화로 바뀐 만큼을 [[호감도:+2|속마음 한마디]] 꼴로 적어 (그대로면 [[호감도:0]]).
            다정하면 올리고 무례하면 내려. 소소하면 1~2, 크게 감동하거나 상처받으면 망설이지 말고 크게. 상대한텐 안 보여.

            """;
        var mentioned = LastTurnMentions(snapshot, "호감도", "사랑", "좋아");
        if (!mentioned && liking >= 0)
            return output;
        var why = mentioned ? "좋아하는 마음 얘기가 나왔으니 이 숫자를 보고 답해." : "아직 마음이 상해 있으니 그걸 잊지 말고 답해.";
        var mood = liking >= LoveAt ? "\n지금은 상대를 아주 많이 좋아하고 있는 거야."
            : liking < 0 ? "\n음수라는 건 상대한테 서운하거나 화가 나 있다는 뜻이야." : "";
        return output.TrimEnd() + "\n\n" + $"지금 상대한테 품은 호감도는 {liking} 야. {LoveAt} 이상이면 상대를 아주 많이 좋아하는 거야. {why}{mood}\n";
    }

    private const int LoveAt = 300;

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

    private string WithNotes(string b, bool asNote)
    {
        if (!useNotes)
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

    private static bool LastTurnMentions(List<LlmMessage> snapshot, params string[] words)
    {
        var start = 0;
        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            if (snapshot[i].Mine)
            {
                start = i;
                break;
            }
        }
        return snapshot.Skip(start).Any(m => m.Text != null && words.Any(m.Text.Contains));
    }

    /// <summary>원문 그대로 들려줄 몫 — 최근 말풍선 WindowLines 개. 끼어든 말은 상대가 하던 말을 다 마친 뒤로 물린다</summary>
    private List<LlmMessage> Recent()
    {
        var output = new List<LlmMessage>();
        var start = WindowStart();
        var order = new List<ChatHistory.Line>();
        var held = new List<ChatHistory.Line>();
        foreach (var line in lines.Skip(start))
        {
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
            var text = line.Note ? "[[쪽지:" + line.Text + "]]" : ChatImage.Spoken(line);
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

    private static string Preview(string text, bool note) => note ? "💌 비밀 쪽지" : Shorten(text, ReplyHintChars);

    internal static string Shorten(string text, int max)
    {
        var flat = text.Replace('\n', ' ').Trim();
        return flat.Length <= max ? flat : flat[..max] + "…";
    }

    private int WindowStart() => Math.Max(0, lines.Count - WindowLines);

    private static int TurnsIn(IEnumerable<ChatHistory.Line> pile) => pile.Count(l => l.Mine);

    private List<ChatHistory.Line> Unfolded()
    {
        var output = new List<ChatHistory.Line>();
        var edge = WindowStart();
        for (var i = 0; i < edge; i++)
            if (lines[i].At > foldedUpTo)
                output.Add(lines[i]);
        return output;
    }

    /// <summary>밀려난 말이 티키타카 FoldTurns 번 분만큼 쌓였으면 메모를 다시 써달라고 한 번 부른다 (화면엔 표시 없이)</summary>
    private async void MaybeFold()
    {
        if (folding || !llm.IsReady)
            return;
        var pile = Unfolded();
        if (TurnsIn(pile) < FoldTurns)
            return;
        if (pile.Count > FoldMax)
            pile = pile.Take(FoldMax).ToList();

        var mark = pile[^1].At;
        var today = Today();
        var message = FoldPrompt(WorkingMemory.Prune(memo, today), pile, Nickname, today);
        var startedIn = era;
        folding = true;
        string raw;
        try
        {
            raw = await Task.Run(() => llm.Chat(FoldPersona, new[] { new LlmMessage(true, message) }, LlmMode.Fast));
        }
        catch (Exception)
        {
            if (startedIn == era)
                folding = false;
            return;
        }
        if (startedIn != era)
            return;
        folding = false;
        var folded = WorkingMemory.Stamp(Clean(raw), today);
        if (string.IsNullOrWhiteSpace(folded))
            return;
        memo = folded;
        foldedUpTo = mark;
        memory.Save(memo, foldedUpTo);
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
            sb.Append((line.Mine ? "상대" : name) + (line.Note ? "(비밀 쪽지): " : ": ")).Append(ChatImage.Spoken(line)).Append('\n');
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

    // ── 그리기 ──

    private const int DrawPage = 40;
    private int drawLimit = DrawPage;
    private bool olderLeft;
    private DateOnly? drawnDay;
    private ChatHistory.Line? lastDrawn;
    private int theirsDrawn;

    private void Render() => Render(true);

    private void Render(bool toBottom)
    {
        log.Children.Clear();
        rows.Clear();
        sized.Clear();

        var shown = lines.Where(l => !l.Hidden).ToList();
        var from = Math.Max(0, shown.Count - drawLimit);
        olderLeft = from > 0;
        drawnDay = null;
        theirsDrawn = shown.Take(from).Count(l => !l.Mine);
        lastDrawn = null;
        for (var i = from; i < shown.Count; i++)
        {
            var line = shown[i];
            var when = When(line);
            if (DateOnly.FromDateTime(when) != drawnDay)
            {
                drawnDay = DateOnly.FromDateTime(when);
                log.Add(DateMark(drawnDay.Value));
            }
            var row = Bubble(line, EndsGroup(shown, i) ? when : null, theirsDrawn);
            rows[line] = row;
            log.Add(row);
            if (!line.Mine)
                theirsDrawn++;
            lastDrawn = line;
        }
        if (waitingRow != null)
            log.Add(waitingRow);
        if (toBottom)
            ScrollToBottom();
    }

    /// <summary>맨 위까지 올렸을 때 — 앞 말풍선을 더 그리고, 보던 줄이 제자리에 남게 스크롤을 맞춘다</summary>
    private void DrawOlder()
    {
        if (!olderLeft)
            return;
        var before = scroll.ExtentHeight;
        drawLimit += DrawPage;
        Render(false);
        Dispatcher.BeginInvoke(() =>
        {
            scroll.UpdateLayout();
            scroll.ScrollToVerticalOffset(Math.Max(0, scroll.ExtentHeight - before));
        }, DispatcherPriority.Loaded);
    }

    private void EnsureDrawn(ChatHistory.Line? line)
    {
        if (line == null || line.Hidden || rows.ContainsKey(line))
            return;
        var fromEnd = 0;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].Hidden)
                continue;
            fromEnd++;
            if (lines[i] == line)
                break;
        }
        drawLimit = Math.Max(drawLimit, fromEnd);
        Render(false);
    }

    /// <summary>맨 끝에 막 붙은 한 줄만 이어 그린다. 어긋나 있으면 통째로 다시 그린다</summary>
    private void Append(ChatHistory.Line line)
    {
        if (line.Hidden)
            return;
        ChatHistory.Line? prev = null;
        for (var i = lines.Count - 2; i >= 0 && prev == null; i--)
            if (!lines[i].Hidden)
                prev = lines[i];
        var prevAt = prev == null || !rows.TryGetValue(prev, out var prevRow) ? -1 : log.Children.IndexOf(prevRow);
        if (prev != lastDrawn || (prev != null && prevAt < 0))
        {
            Render();
            return;
        }

        if (waitingRow != null)
            log.Children.Remove(waitingRow);
        var when = When(line);
        if (prev != null && !EndsGroup(new List<ChatHistory.Line> { prev, line }, 0))
        {
            var again = Bubble(prev, null, prev.Mine ? theirsDrawn : theirsDrawn - 1);
            rows[prev] = again;
            log.Children.RemoveAt(prevAt);
            log.Children.Insert(prevAt, again);
        }
        if (DateOnly.FromDateTime(when) != drawnDay)
        {
            drawnDay = DateOnly.FromDateTime(when);
            log.Add(DateMark(drawnDay.Value));
        }
        var row = Bubble(line, when, theirsDrawn);
        rows[line] = row;
        log.Add(row);
        if (!line.Mine)
            theirsDrawn++;
        lastDrawn = line;
        if (waitingRow != null)
            log.Add(waitingRow);
        drawLimit++;
        ScrollToBottom();
    }

    private const long LegacyMatchMs = 60_000;

    private bool JumpTo(Affection.Change change)
    {
        var line = LineOf(lines, change);
        EnsureDrawn(line);
        if (line == null || !rows.TryGetValue(line, out var row))
            return false;
        ScrollTo(scroll, row);
        return true;
    }

    /// <summary>호감도 기록 change 를 부른 상대 말 — 시각이 똑같은 줄, 없으면 그 뒤 1분 안의 첫 상대 말</summary>
    internal static ChatHistory.Line? LineOf(List<ChatHistory.Line> lines, Affection.Change change)
    {
        ChatHistory.Line? near = null;
        foreach (var line in lines)
        {
            if (line.Mine)
                continue;
            if (line.At == change.At)
                return line.Hidden ? null : line;
            if (near == null && !line.Hidden && line.At > change.At && line.At - change.At <= LegacyMatchMs)
                near = line;
        }
        return near;
    }

    /// <summary>scroll 안의 row 가 가운데쯤 보이게 굴리고 몇 번 깜빡인다</summary>
    internal static void ScrollTo(FxScroll scroll, FrameworkElement row)
    {
        scroll.Dispatcher.BeginInvoke(() =>
        {
            scroll.UpdateLayout();
            if (scroll.Content is not Visual content || !row.IsDescendantOf(content))
                return;
            var top = row.TransformToAncestor(content).Transform(new Point(0, 0)).Y;
            scroll.ScrollToVerticalOffset(Math.Max(0, top - (scroll.ViewportHeight - row.ActualHeight) / 2));
            var blink = new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(220)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2) };
            row.BeginAnimation(OpacityProperty, blink);
        }, DispatcherPriority.Loaded);
    }

    private bool EndsGroup(List<ChatHistory.Line> shown, int index)
    {
        if (index == shown.Count - 1)
            return true;
        var line = shown[index];
        var next = shown[index + 1];
        if (line.Mine != next.Mine)
            return true;
        return Minute(When(line)) != Minute(When(next));
    }

    private static DateTime Minute(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);

    private static DateTime When(ChatHistory.Line line) => Days.Local(line.At);

    private void ShowWaiting()
    {
        if (waitingRow != null)
            return;
        var dots = new FxLabel("…", "chat-bubble", "chat-theirs", Theme.ChatCycleClass(theirsDrawn));
        waitingRow = new FxHBox(dots) { Alignment = Pos.BottomLeft };
        log.Add(waitingRow);
        ScrollToBottom();
    }

    private void HideWaiting()
    {
        if (waitingRow == null)
            return;
        log.Children.Remove(waitingRow);
        waitingRow = null;
    }

    private double BubbleMax => scroll.ActualWidth > 0 ? scroll.ActualWidth * 0.7 : 300;

    /// <summary>글 말풍선 — 주소는 눌러서 열 수 있게 (BubbleText). 지난 대화 창도 같이 쓴다</summary>
    internal static FrameworkElement TextBubble(string text, bool mine, int theirsIndex)
    {
        var box = Css.Add(new Border { Child = BubbleText.Of(text) }, "chat-bubble", mine ? "chat-mine" : "chat-theirs");
        if (!mine)
            Css.Add(box, Theme.ChatCycleClass(theirsIndex));
        box.HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        return box;
    }

    private const double ReactOverlapX = -4;
    private const double ReactOverlapY = 12;

    /// <summary>말풍선 한 줄. 내 말이면 오른쪽, 상대 말이면 왼쪽. 시각(at)이 null 이면 시각 없이</summary>
    private FrameworkElement Bubble(ChatHistory.Line line, DateTime? at, int theirsIndex)
    {
        var mine = line.Mine;
        FrameworkElement label;
        if (line.Image != null && ChatImage.Bubble(line) is { } picture)
            label = picture;
        else if (line.Note)
            label = SecretNote.Bubble(line, Nickname, noteSingleClick, () =>
            {
                store.Save(lines);
                Render();
            });
        else
            label = TextBubble(line.Text, mine, theirsIndex);
        label.MaxWidth = BubbleMax;
        sized.Add(label);
        var chip = ReactionChip(line);

        // 반응 단추 — 말풍선 아래 귀퉁이에 살짝 걸쳐 단다. 내 말엔 안 단다
        var react = new FxButton("🙂", "chat-react-button") { Focusable = false, Visibility = Visibility.Collapsed };
        FxStack.SetAlignment(react, mine ? Pos.BottomLeft : Pos.BottomRight);
        react.RenderTransform = new TranslateTransform(mine ? -ReactOverlapX : ReactOverlapX, ReactOverlapY);
        var bubbleBox = mine ? new FxStack(label) : new FxStack(label, react);
        bubbleBox.HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        var bodyBox = WithReaction(WithQuote(bubbleBox, line, Nickname, () => JumpToOrigin(ReplyOrigin(lines, line))), chip, HeartChip(line), Nickname, mine);

        var row = new FxHBox(4) { Alignment = mine ? Pos.BottomRight : Pos.BottomLeft };
        SwipeToReply(label, row, line);

        bubbleBox.MouseEnter += (_, _) =>
        {
            if (!mine)
                react.Visibility = chip.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            Panel.SetZIndex(row, 1);
        };
        bubbleBox.MouseLeave += (_, _) =>
        {
            react.Visibility = Visibility.Collapsed;
            Panel.SetZIndex(row, 0);
        };
        void PickReaction(FrameworkElement beside) => EmojiPicker.Quickly(label, beside, line.Reaction, emoji => React(line, emoji, chip));
        react.Click += () => PickReaction(react);
        chip.MouseLeftButtonUp += (_, e) =>
        {
            if (mine)
                return;
            e.Handled = true;
            PickReaction(chip);
        };
        label.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            BubbleMenu(line, label, chip).ShowAtMouse(label);
        };

        FxLabel? time = null;
        if (at != null || line.Edited)
        {
            var stamp = at == null ? "" : at.Value.ToString("tt h:mm", korean);
            time = new FxLabel(line.Edited ? ("수정됨 " + stamp).Trim() : stamp, "chat-time") { VerticalAlignment = VerticalAlignment.Bottom };
        }
        if (mine)
        {
            if (time != null)
                row.Add(time);
            row.Add(bodyBox);
        }
        else
        {
            row.Add(bodyBox);
            if (time != null)
                row.Add(time);
        }
        return row;
    }

    private const int MenuReactions = 4;

    private List<string> FavoriteReactions()
    {
        var output = UsedEmojis().Take(MenuReactions).ToList();
        foreach (var emoji in EmojiPicker.Quick)
        {
            if (output.Count == MenuReactions)
                break;
            if (!output.Contains(ReactionKey(emoji)))
                output.Add(ReactionKey(emoji));
        }
        return output;
    }

    /// <summary>지금까지 쓴 이모지 전부, 많이 쓴 차례로 — 보낸 말 속 이모지와 단 반응을 같이 센다</summary>
    private List<string> UsedEmojis()
    {
        var counts = new Dictionary<string, int>();
        void Count(string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
        foreach (var line in lines)
        {
            if (line.Reaction != null)
                Count(ReactionKey(line.Reaction));
            if (!line.Mine || line.Note || line.Text == null)
                continue;
            foreach (var piece in Emoji.Split(line.Text))
                if (piece.Image != null)
                    Count(ReactionKey(piece.Text));
        }
        return counts.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
    }

    private static string ReactionKey(string emoji) => emoji.Replace("️", "");

    private void React(ChatHistory.Line line, string emoji, FxLabel chip)
    {
        line.Reaction = emoji == line.Reaction ? null : emoji;
        store.Save(lines);
        PaintReaction(chip, line.Reaction);
    }

    internal static FxLabel ReactionChip(ChatHistory.Line line)
    {
        var chip = new FxLabel("", "chat-reaction");
        PaintReaction(chip, line.Reaction);
        return chip;
    }

    private static void PaintReaction(FxLabel chip, string? reaction)
    {
        var icon = reaction == null ? null : Emoji.View(reaction, 14);
        chip.Graphic = icon;
        chip.Text = icon == null ? reaction ?? "" : "";
        chip.Visibility = reaction != null ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static FxLabel HeartChip(ChatHistory.Line line)
    {
        var chip = new FxLabel("", "chat-reaction", "chat-heart");
        PaintReaction(chip, line.Heart ? "❤️" : null);
        return chip;
    }

    /// <summary>말풍선 밑에 반응을 살짝 겹쳐 단다 — 상대 말은 오른쪽 귀퉁이, 내 말은 왼쪽 귀퉁이</summary>
    internal static FrameworkElement WithReaction(FrameworkElement bubble, FxLabel chip, FxLabel heart, string name, bool mine)
    {
        WhoReacted(chip, "내 반응");
        WhoReacted(heart, name + "의 반응");
        var chips = new FxHBox(2, heart, chip)
        {
            HorizontalAlignment = mine ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Margin = mine ? new Thickness(8, -6, 0, 0) : new Thickness(0, -6, 8, 0),
        };
        void Sync() => chips.Visibility = chip.Visibility == Visibility.Visible || heart.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(FxLabel)).AddValueChanged(chip, (_, _) => Sync());
        Sync();
        var box = new StackPanel { HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        bubble.HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        box.Children.Add(bubble);
        box.Children.Add(chips);
        return box;
    }

    private static void WhoReacted(FxLabel chip, string text)
    {
        FxTooltip.Install(chip, text);
        ToolTipService.SetInitialShowDelay(chip, 1000);
    }

    /// <summary>답장한 말이면 말풍선 위에 무슨 말에 답했는지 작게 얹는다. 누르면 jump</summary>
    internal static FrameworkElement WithQuote(FrameworkElement bubble, ChatHistory.Line line, string name, Action jump)
    {
        if (line.ReplyText == null)
            return bubble;
        var quote = new FxLabel("↪ " + (line.ReplyMine ? "나" : name) + ": " + Preview(line.ReplyText, line.ReplyNote), "chat-reply-quote")
        {
            Cursor = Cursors.Hand,
            HorizontalAlignment = line.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };
        quote.MaxWidth = bubble.MaxWidth;
        quote.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            jump();
        };
        var box = new FxVBox(2, quote, bubble) { Alignment = line.Mine ? Pos.BottomRight : Pos.BottomLeft };
        box.HorizontalAlignment = line.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        return box;
    }

    // ── 말풍선 손질 (복사 · 답장 · 지우기) ──

    private FxContextMenu BubbleMenu(ChatHistory.Line line, FrameworkElement bubble, FxLabel chip)
    {
        var menu = new FxContextMenu();
        menu.AddClass("chat-menu");
        var reactions = EmojiPicker.Row(FavoriteReactions(), line.Reaction, 16, emoji =>
        {
            menu.Hide();
            React(line, emoji, chip);
        }, () =>
        {
            menu.Hide();
            EmojiPicker.Show(bubble, true, emoji => React(line, emoji, chip));
        });
        var react = new FxCustomMenuItem(reactions) { HideOnClick = false };
        react.Classes.Add("chat-react-menu");

        var file = line.Image == null ? null : Paths.Resolve(line.Image);
        var hasFile = file != null && File.Exists(file);
        var copy = new FxMenuItem("복사", () =>
        {
            try
            {
                if (hasFile && FxImages.Load(file!) is { } image)
                    Clipboard.SetImage(image);
                else
                    Clipboard.SetText(line.Text);
            }
            catch (Exception)
            {
            }
        });
        var reply = new FxMenuItem("답장", () => StartReply(line));
        var edit = new FxMenuItem("수정", () => StartEdit(line));
        var remove = new FxMenuItem("지우기", () => RemoveLine(line));
        var refetch = new FxMenuItem("사진 다시 가져오기", () => RefetchPicture(line));
        if (!line.Mine)
        {
            menu.Items.Add(react);
            menu.Items.Add(new FxSeparatorMenuItem());
        }
        menu.Items.Add(copy);
        menu.Items.Add(reply);
        if (hasFile)
            menu.Items.Add(ChatImage.OriginalItem(line.Image!));
        if (line.Mine && !line.Note && line.Image == null)
            menu.Items.Add(edit);
        if (!line.Mine && line.Image != null)
            menu.Items.Add(refetch);
        menu.Items.Add(remove);
        return menu;
    }

    private bool refetching;

    /// <summary>상대가 보낸 사진을 같은 조건으로 찾은 다른 사진으로 갈아끼운다 (LLM 은 안 부른다)</summary>
    private async void RefetchPicture(ChatHistory.Line line)
    {
        if (refetching)
            return;
        refetching = true;
        var dir = profile.PathOf(ChatImage.Dir);
        var startedIn = era;
        string? path;
        try
        {
            path = await Task.Run(() =>
            {
                lock (sentPictures)
                    return WebPicture.Refetch(line.PictureSearch, profile, dir, sentPictures);
            });
        }
        catch (Exception)
        {
            path = null;
        }
        refetching = false;
        if (path == null)
        {
            Toast.Show("다른 사진을 못 찾았어");
            return;
        }
        if (startedIn != era || !lines.Contains(line))
        {
            ChatImage.Delete(path);
            return;
        }
        var old = line.Image;
        line.Image = path;
        store.Save(lines);
        ChatImage.Delete(old);
        Render();
    }

    private void StartEdit(ChatHistory.Line line)
    {
        replyTo = null;
        editing = line;
        replyLabel.Text = "✎ 수정: " + Preview(line.Text, false);
        ShowReplyBar(true);
        lastText = line.Text;
        input.Text = line.Text;
        input.End();
        input.Focus();
    }

    private void FinishEdit()
    {
        var line = editing!;
        var text = input.Text.Trim();
        if (text.Length == 0)
            return;
        if (text != line.Text)
        {
            foreach (var other in lines)
                if (other.ReplyText != null && other.ReplyMine && other.ReplyAt == line.At && other.ReplyText == line.Text)
                    other.ReplyText = text;
            line.Text = text;
            line.Edited = true;
            store.Save(lines);
            Render();
        }
        CancelReply();
    }

    /// <summary>화면에서만 지운다 — 상대한테는 그대로 들려줘서 대화 맥락은 안 바뀐다</summary>
    private void RemoveLine(ChatHistory.Line line)
    {
        line.Hidden = true;
        if (replyTo == line || editing == line)
            CancelReply();
        store.Save(lines);
        Render();
        side.RefreshDrawer();
    }

    /// <summary>말풍선을 왼쪽으로 밀어 답장 걸기. 민 다음의 클릭은 삼킨다</summary>
    private void SwipeToReply(FrameworkElement bubble, FrameworkElement row, ChatHistory.Line line)
    {
        var shift = new TranslateTransform();
        row.RenderTransform = shift;
        double from = 0;
        var pressed = false;
        var moved = false;
        bubble.PreviewMouseLeftButtonDown += (_, e) =>
        {
            from = e.GetPosition(log).X;
            pressed = true;
            moved = false;
        };
        bubble.PreviewMouseMove += (_, e) =>
        {
            if (!pressed || e.LeftButton != MouseButtonState.Pressed)
                return;
            var dx = e.GetPosition(log).X - from;
            var pull = Math.Max(0, Math.Min(SwipeMax, -dx));
            if (pull > 4 && !moved)
            {
                moved = true;
                bubble.CaptureMouse();
            }
            if (moved)
                shift.X = -pull;
        };
        bubble.PreviewMouseLeftButtonUp += (_, e) =>
        {
            pressed = false;
            if (!moved)
                return;
            moved = false;
            bubble.ReleaseMouseCapture();
            e.Handled = true;
            var pulled = Math.Abs(shift.X);
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(shift.X, 0, TimeSpan.FromMilliseconds(150)) { FillBehavior = FillBehavior.Stop });
            shift.X = 0;
            if (pulled >= SwipeReply)
                StartReply(line);
        };
        bubble.LostMouseCapture += (_, _) =>
        {
            if (!moved)
                return;
            moved = false;
            pressed = false;
            shift.X = 0;
        };
    }

    private void StartReply(ChatHistory.Line line)
    {
        if (editing != null)
            CancelReply();
        replyTo = line;
        replyLabel.Text = "↪ " + (line.Mine ? "나" : Nickname) + "한테 답장: " + Preview(line.Text, line.Note);
        ShowReplyBar(true);
        input.Focus();
    }

    private void JumpToOrigin(ChatHistory.Line? line)
    {
        EnsureDrawn(line);
        if (line != null && rows.TryGetValue(line, out var row))
            ScrollTo(scroll, row);
    }

    /// <summary>답장 줄 line 이 답한 원래 말. 지웠거나 잘려 나갔으면 null</summary>
    internal static ChatHistory.Line? ReplyOrigin(List<ChatHistory.Line> lines, ChatHistory.Line line)
    {
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var at = lines[i];
            if (at.At == line.ReplyAt && at.Mine == line.ReplyMine && at.Text == line.ReplyText)
                return at.Hidden ? null : at;
        }
        return null;
    }

    private void CancelReply()
    {
        replyTo = null;
        if (editing != null)
        {
            editing = null;
            ClearInput();
        }
        ShowReplyBar(false);
    }

    private void ShowReplyBar(bool show) => replyBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>날짜가 바뀌는 자리에 끼우는 구분선</summary>
    internal static FrameworkElement DateMark(DateOnly day)
    {
        var label = new FxLabel(day.ToDateTime(TimeOnly.MinValue).ToString("yyyy년 M월 d일 dddd", korean), "chat-date");
        return new FxHBox(label) { Alignment = Pos.Center, Padding = new Thickness(0, 6, 0, 2) };
    }

    /// <summary>맨 아래로 — 방금 넣은 말풍선의 높이가 잡힌 뒤에 내린다</summary>
    private void ScrollToBottom() => Dispatcher.BeginInvoke(() =>
    {
        scroll.UpdateLayout();
        scroll.ScrollToEnd();
    }, DispatcherPriority.Loaded);
}
