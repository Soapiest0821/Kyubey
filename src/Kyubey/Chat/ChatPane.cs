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
/// 상대 답은 한 번에 받아서 말풍선 1~3개로 끊어 뜸을 들이며 하나씩 올린다 (Say).
/// 프롬프트를 짓고 답을 풀고 기억을 접는 건 ChatMind 가 한다. 여기는 언제 묻고 어떻게 보여줄지만 안다.
///
/// 실패하면 아무것도 안 띄우고 pending 으로 기억만 해둔 뒤, 다음에 입력칸이 포커스를 받을 때 다시 던진다.
/// 수다 화면 밖에서 올라온 상대 말은 안 읽은 말로 세어 Main 이 그림 옆 배지로 띄운다.
/// 한참 조용하면 상대가 먼저 말을 건다 (MaybeNudge, 하루 한 번). "채팅 삭제" 뒤엔 원칙적으로 입을 다문다 (Silent).
/// </summary>
public sealed partial class ChatPane : Grid
{
    public const int DefaultTypingMsPerByte = 150;

    private static readonly Thickness Pad = new(20, 16, 20, 16);
    private const double MascotGap = 24;
    private const double SideWidth = 225;
    private const double SideGap = 16;

    /// <summary>그림이 좁거나 없어도 오른쪽 탭이 읽히게 비워두는 가장 좁은 폭</summary>
    public const double SideMinWidth = 170;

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
    private const double SwipeReply = 50;
    private const double SwipeMax = 80;
    private const string PromptTail = "한테 말 걸기";
    private const long NudgeAfterMs = 5 * 60 * 60 * 1000L;
    /// <summary>먼저 말 걸 때가 되면 1분마다 이 확률로 건다 — 평균 1시간 반쯤 뒤, 아무 때나</summary>
    private const double NudgeChancePerMinute = 1.0 / 90;
    private const long NudgeBackoffMaxMs = 7 * 24 * HourMs;
    /// <summary>기다리는 말을 읽고 이만큼 답이 없으면 호감도가 깎이고, 늦게 보낸 답에 그만큼 걸렸다고 적어둔다</summary>
    private const long ReadIgnoreMs = 2 * HourMs;
    /// <summary>기다리는 말을 이만큼 안 읽고 있다가 답하면 그만큼 걸렸다고 적어둔다</summary>
    private const long LongUnreadMs = 12 * HourMs;
    private const int IgnoreSting = 3;
    private const int IgnoreStingStep = 2;
    private const int IgnoreStingMax = 10;
    private static readonly string[] ignoreReasons =
    {
        "읽었으면서 답이 없네…",
        "읽씹이야…?",
        "나 혼자 기다렸잖아",
        "답 기다렸는데…",
        "바쁜 거겠지… 그래도 서운해",
    };
    private const long FocusBounceMs = 2000;
    private const long ReplyWaitMs = 3000;
    private const long ReplyWaitLongMs = 5000;
    private const long ReplyWaitMaxMs = 10000;
    /// <summary>길게 치는 중이라 상대가 기다릴 때 다시 돌아보는 틈</summary>
    private const int HoldCheckMs = 300;
    /// <summary>기다려 달라는 말에 대답도 없이 그냥 기다릴 확률</summary>
    private const double WaitAckSkipChance = 0.15;
    /// <summary>대답이 너무 바로 뜨지 않게 두는 틈</summary>
    private const int WaitAckMinMs = 800;
    /// <summary>이보다 길면 짧은 대답이 아니라 딴소리라 버린다</summary>
    private const int WaitAckMaxChars = 20;

    private readonly ILlmClient llm;
    private readonly ChatProfile profile;
    /// <summary>상대의 머릿속 — 대화 · 기억 · 호감도를 들고 프롬프트를 짓고 답을 푼다. 이 화면은 언제 묻고 어떻게 보여줄지만 정한다</summary>
    private readonly ChatMind mind;
    private List<ChatHistory.Line> lines => mind.Lines;
    private int liking => mind.Liking;
    private Affection affection => mind.Affection;
    private ChatStatus status => mind.Status;
    private ChatHistory store => mind.Store;
    private List<string> justDone => mind.JustDone;
    private readonly ChatArchive archive;
    private bool writingStatus;
    private readonly Presence presence;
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
    private string? likingReasons;
    private bool proactive = true;
    private bool noteSingleClick;
    private bool typingDelay = true;
    private int typingMsPerByte = DefaultTypingMsPerByte;

    private readonly FxLabel replyLabel = new("", "chat-reply-bar-text");
    private readonly FxHBox replyBar = new(6);
    private readonly Image attachedView = new() { Height = AttachThumb, MaxWidth = AttachThumb * 2, Stretch = Stretch.Uniform };
    private readonly FxHBox attachBar = new(8);
    private readonly FxHBox noteBar = new(6);
    /// <summary>다음에 보내는 말을 비밀 쪽지로 접어 올릴지 (+ 메뉴)</summary>
    private bool noteNext;
    private string? attached;
    /// <summary>입력칸 위에 올려둔 문서. 사진(attached)과 둘 중 하나만 올라간다</summary>
    private ChatFile.Taken? attachedFile;
    private readonly FxLabel attachedName = new("", "chat-reply-bar-text");
    private ChatHistory.Line? replyTo;
    private ChatHistory.Line? editing;

    private bool retired;
    private bool folding;
    private bool asking;
    private FrameworkElement? waitingRow;
    private bool pending;
    private bool queued;
    /// <summary>내가 마지막으로 치거나 보낸 뒤 이만큼 조용하면 상대가 답한다. 켜져 있는 동안 늘기만 한다 (NextWait)</summary>
    private long replyWaitMs = ReplyWaitMs;
    private long lastInputAt;
    private readonly DispatcherTimer replyClock = new();
    private ChatHistory.Line? quoteNext;
    private WebPicture.Found? pictureNext;
    /// <summary>말풍선을 다 올린 뒤에 올릴 서류</summary>
    private ChatFile.Taken? paperNext;
    /// <summary>하던 말을 다 하고 나서 올릴 할 일 카드</summary>
    private TodoCard? cardNext;

    /// <summary>채팅에 올릴 할 일 카드. Line 은 올린 뒤의 그 줄</summary>
    private sealed class TodoCard(List<ChatHistory.TodoNote> todos)
    {
        public List<ChatHistory.TodoNote> Todos { get; } = todos;
        public ChatHistory.Line? Line { get; set; }
    }
    private bool greeted;
    private int unread;
    private int era;
    private long readAt;
    private long focusAt;
    private long waitingAt;
    private long waitReadAt;
    private long stungAt;
    private int ignoredNudges;
    private long talkedAt;
    private long nudgedAt;
    private string todoNaggedOn = "";
    private long clearedAt;
    private long silenceRolledTo;
    private bool silenceCaughtUp;
    private readonly DispatcherTimer silenceClock = new() { Interval = TimeSpan.FromMinutes(1) };
    private TodoDesk desk = new();
    private Func<List<TodoLine>> todoItems => desk.Items;
    /// <summary>끝냈다는 말이 있나 여기까지 봤다 (내 말의 At)</summary>
    private long todoCheckedAt;
    private readonly FxHBox todoBar = new(6);
    /// <summary>답하기 전에 얼마나 생각할지 (Settings.ChatThinking)</summary>
    private LlmMode replyMode = LlmMode.Minimal;
    private Action<string> onMadoka = _ => { };
    private long blurAt;
    /// <summary>말풍선 폭 — 대화 칸 폭의 70%. 대화 칸 폭이 바뀌면 그려둔 말풍선들도 따라간다</summary>
    private readonly List<FrameworkElement> sized = new();

    /// <summary>오늘 할 일을 보고 고치는 손 — 실제로는 TodoPane 이 한다</summary>
    public sealed class TodoDesk
    {
        public Func<List<TodoLine>> Items { get; init; } = () => new List<TodoLine>();
        /// <summary>내용 · 마감 · 호감도 폭대로 새로 적고 그 id. 이미 있거나 못 적었으면 null</summary>
        public Func<ChatTodo.Written, string?> Write { get; init; } = _ => null;
        /// <summary>체크하거나 푼다. 바뀐 게 없으면 false</summary>
        public Func<string, bool, bool> Mark { get; init; } = (_, _) => false;
        /// <summary>오늘 할 일 하나의 지금 모습. 오늘 목록에 없으면 null</summary>
        public Func<ChatHistory.TodoNote, ChatHistory.TodoNote?> Find { get; init; } = _ => null;
        public Action<string> Erase { get; init; } = _ => { };
        /// <summary>고치거나 뺀다. 되돌리는 일을 돌려주고, 바뀐 게 없으면 null</summary>
        public Func<string, ChatTodo.Edited, Action?> Edit { get; init; } = (_, _) => null;
        /// <summary>지켜볼 파일을 고르게 한다</summary>
        public Func<string, bool> PickFile { get; init; } = _ => false;
    }

    public ChatPane(ILlmClient llm, ChatProfile profile, BasePrompt basePrompt, Action onExit, Action<int> onUnread)
    {
        this.llm = llm;
        this.profile = profile;
        archive = new ChatArchive(profile.PathOf(ChatProfile.ArchiveDir));
        presence = new Presence(profile.PathOf("presence.json"));
        mind = new ChatMind(profile, basePrompt) { Todos = () => desk.Items() };
        mind.LikingChanged += ShowLikingLabel;
        mind.LinesChanged += Render;
        this.onExit = onExit;
        this.onUnread = onUnread;
        side = new ChatSide(this);
        silenceClock.Tick += (_, _) =>
        {
            if (silenceCaughtUp)
                RollSilence();
            StingIfIgnored();
            if (Random.Shared.NextDouble() < NudgeChancePerMinute)
                MaybeNudge();
        };
        silenceClock.Start();
        replyClock.Tick += (_, _) => AskIfQuiet();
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
        var emojiButton = new FxButton("🙂", "chat-emoji-button") { Focusable = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 36, 0) };
        emojiButton.Click += () => EmojiPicker.Show(emojiButton, false, emoji =>
        {
            input.SelectedText = emoji;
            input.CaretIndex = input.SelectionStart + input.SelectionLength;
            input.SelectionLength = 0;
            input.Focus();
        });
        var plusButton = new FxButton("+", "chat-emoji-button", "chat-plus-button") { Focusable = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        plusButton.Click += () => PlusMenu().ShowAbove(plusButton);
        var inputBox = new Grid();
        inputBox.Children.Add(input);
        inputBox.Children.Add(emojiButton);
        inputBox.Children.Add(plusButton);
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
        attachedName.MaxWidth = double.MaxValue;
        FxBox.SetGrow(attachedName, true);
        attachBar.Add(attachedView, attachedName, cancelAttach);
        Css.Add(attachBar, "chat-reply-bar");
        attachBar.Alignment = Pos.CenterLeft;
        ShowAttached(null);

        var noteLabel = new FxLabel("💌 비밀 쪽지로 보내기", "chat-reply-bar-text");
        var cancelNote = new FxButton("✕", "chat-reply-cancel") { Focusable = false };
        cancelNote.Click += () => SetNoteNext(false);
        noteBar.Add(noteLabel, FxRegion.Spacer(), cancelNote);
        Css.Add(noteBar, "chat-reply-bar");
        noteBar.Alignment = Pos.CenterLeft;
        SetNoteNext(false);
        Css.Add(todoBar, "chat-reply-bar");
        todoBar.Alignment = Pos.CenterLeft;
        HideTodoBar();
        var bottom = new FxVBox(todoBar, replyBar, noteBar, attachBar, inputRow);

        // 탐색기나 브라우저에서 끌어다 놓은 그림 · 문서
        AllowDrop = true;
        Background = Brushes.Transparent;
        DragOver += (_, e) =>
        {
            e.Effects = HoldsImage(e.Data) || FileIn(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (ImageIn(e.Data) is { } dropped)
                Attach(dropped);
            else if (FileIn(e.Data) is { } file)
                AttachFile(file);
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
        input.TextChanged += (_, _) => NoteInput();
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
        ReadPresence();
        ShowLikingLabel();
        ShowName();

        greeted = lines.Count > 0 || clearedAt > 0;
        Render();
    }

    private void ReadPresence()
    {
        var seen = presence.Load();
        readAt = seen.ReadAt;
        focusAt = seen.FocusAt;
        talkedAt = seen.TalkedAt;
        nudgedAt = seen.NudgedAt;
        todoNaggedOn = seen.TodoNaggedOn ?? "";
        clearedAt = seen.ClearedAt;
        silenceRolledTo = seen.SilenceRolledTo;
        waitingAt = seen.WaitingAt;
        waitReadAt = seen.WaitReadAt;
        stungAt = seen.StungAt;
        ignoredNudges = seen.IgnoredNudges;
    }

    /// <summary>다른 기기에서 바뀐 기록으로 화면을 맞춘다. 치던 글과 보던 자리는 그대로 둔다</summary>
    public void Reread()
    {
        if (retired)
            return;
        var talked = lines.Count > 0;
        var waiting = talked && lines[^1].Mine;
        var atBottom = scroll.VerticalOffset >= scroll.ScrollableHeight - 4;
        mind.Reread();
        ReadPresence();
        greeted = greeted || lines.Count > 0 || clearedAt > 0;
        if (talked && lines.Count == 0)
            DropRequests(); // 다른 기기에서 대화를 지웠다 — 받던 답이 빈 대화에 떨어지지 않게
        else if (waiting && !lines[^1].Mine && !asking)
            pending = false; // 못 받고 있던 답을 다른 기기가 받아 왔다
        if (replyTo != null && !lines.Contains(replyTo) || editing != null && !lines.Contains(editing))
            CancelReply();
        if (ReadAll())
            SetUnread(0);
        ShowName();
        Render(atBottom);
        side.Refresh();
    }

    /// <summary>기다리던 답과 접던 기억을 다 버린다</summary>
    private void DropRequests()
    {
        era++;
        asking = false;
        HideWaiting();
        folding = false;
        pending = false;
        queued = false;
        replyClock.Stop();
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

        focusAt = now;
        SavePresence();

        silenceCaughtUp = true;
        RollSilence();
    }

    private void MarkRead()
    {
        readAt = Days.NowMs();
        NoteSeen();
        SavePresence();
    }

    /// <summary>기다리는 말을 처음 본 때를 찍어둔다 — 안 읽은 시간과 읽고 답 안 한 시간을 가르는 자리</summary>
    private void NoteSeen()
    {
        if (waitingAt > 0 && waitReadAt == 0 && lines.Count > 0 && !lines[^1].Mine)
            waitReadAt = Days.NowMs();
    }

    private bool LeftScreen()
    {
        var window = Window.GetWindow(this);
        return window == null || !window.IsActive || !window.IsVisible;
    }

    private bool ReadAll() => lines.Count == 0 || readAt >= lines[^1].At;

    internal ChatArchive Archive => archive;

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
        var persona = mind.StatusPersona();
        var ask = mind.BuildStatusAsk();
        writingStatus = true;
        try
        {
            var raw = await Task.Run(() => llm.Chat(persona, new[] { new LlmMessage(true, ask) }, replyMode));
            var written = ChatMind.StatusLine(raw);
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

    /// <summary>상대 그림을 눌러서 이 화면으로 들어올 때</summary>
    public void Enter()
    {
        NoteSeen();
        SavePresence();
        SetUnread(0);
        side.Reset();
        MaybeRewriteStatus();
        ChatAvatar.Refresh(profile, side.RefreshMembers);
        if (!greeted)
        {
            greeted = true;
            AddLine(mind.Fill(mind.Greeting), false);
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
        DropRequests();
        if (keep)
            archive.Save(lines, affection.SnapshotOf(liking));
        else
            foreach (var line in lines)
            {
                ChatImage.Delete(line.Image);
                ChatImage.Delete(line.File);
            }
        lines.Clear();
        store.Save(lines);
        affection.ClearHistory(liking);

        CancelReply();
        SetNoteNext(false);
        side.Refresh();
        SetUnread(0);
        greeted = true;
        clearedAt = Days.NowMs();
        silenceRolledTo = clearedAt;
        waitingAt = 0;
        waitReadAt = 0;
        ignoredNudges = 0;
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
        var openings = profile.OpeningLines ?? afterClear;
        var pick = openings[Random.Shared.Next(openings.Count)];
        StartWaiting();
        asking = true;
        Say(ChatMind.Split(pick), 0, era, 0, false, Days.NowMs());
    }

    private void SavePresence() => presence.Save(new Presence.Snapshot
    {
        ReadAt = readAt, FocusAt = focusAt, TalkedAt = talkedAt, NudgedAt = nudgedAt, TodoNaggedOn = todoNaggedOn,
        ClearedAt = clearedAt, SilenceRolledTo = silenceRolledTo, WaitingAt = waitingAt, WaitReadAt = waitReadAt, StungAt = stungAt, IgnoredNudges = ignoredNudges,
    });

    /// <summary>상대가 먼저 말을 꺼냈거나 물어봤다 — 내 답을 기다리기 시작한다 (이미 기다리던 중이면 그때부터 계속)</summary>
    private void StartWaiting() => StartWaiting(Days.NowMs());

    private void StartWaiting(long at)
    {
        if (waitingAt > 0)
            return;
        waitingAt = at;
        waitReadAt = 0;
        SavePresence();
    }

    /// <summary>기다리던 말에 드디어 답할 때 — 안 읽고 둔 시간, 읽고도 답 안 한 시간이 길었으면 내 줄에 적어둔다</summary>
    private void StopWaiting(ChatHistory.Line mine)
    {
        if (waitingAt == 0)
            return;
        ChatHistory.Line? theirs = null;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i] == mine)
                continue;
            if (lines[i].Mine)
                break;
            theirs = lines[i];
            break;
        }
        if (theirs != null)
        {
            var seenAt = waitReadAt > 0 ? waitReadAt : mine.At;
            var unread = seenAt - theirs.At;
            var ignored = mine.At - seenAt;
            if (unread >= LongUnreadMs)
                mine.UnreadMs = unread;
            if (ignored >= ReadIgnoreMs)
                mine.IgnoredMs = ignored;
        }
        waitingAt = 0;
        waitReadAt = 0;
        ignoredNudges = 0;
    }

    /// <summary>먼저 건 말을 다 읽고도 한참 답이 없으면 호감도를 한 번 깎는다. 연달아 씹힐수록 더 많이</summary>
    private void StingIfIgnored()
    {
        if (waitingAt == 0 || stungAt == waitingAt || asking || lines.Count == 0)
            return;
        var last = lines[^1];
        var seenAt = waitReadAt > 0 ? waitReadAt : readAt;
        if (last.Mine || readAt < last.At || Days.NowMs() - seenAt < ReadIgnoreMs)
            return;
        var delta = -Math.Min(IgnoreStingMax, IgnoreSting + IgnoreStingStep * ignoredNudges);
        stungAt = waitingAt;
        SavePresence();
        mind.ShiftLiking(delta, ignoreReasons[Random.Shared.Next(ignoreReasons.Length)], waitingAt);
    }

    // ── 호감도 · 이름 · 프롬프트 ──

    /// <summary>상대의 머릿속 — 프롬프트 창과 위젯이 안내문 · 호감도를 읽고 고칠 때</summary>
    public ChatMind Mind => mind;

    public void SetLikingDisplay(bool show, IReadOnlyList<string>? emojis, string? reasons)
    {
        showLiking = show;
        likingEmojis = emojis;
        likingReasons = reasons;
        ShowLikingLabel();
    }

    public void SetNoteOptions(bool use, bool singleClick)
    {
        mind.UseNotes = use;
        noteSingleClick = singleClick;
        if (!use)
            SetNoteNext(false);
        Render();
    }

    public void SetThinking(string level) => replyMode = level == Settings.ThinkingLow ? LlmMode.Fast : LlmMode.Minimal;

    public void SetTypingDelay(bool on, int msPerByte)
    {
        typingDelay = on;
        typingMsPerByte = Math.Max(0, msPerByte);
    }

    public IReadOnlyList<string>? LikingEmojis => likingEmojis;

    public bool NoteSingleClick => noteSingleClick;

    public Func<Affection.Change, bool> ReasonRevealed => affection.Revealed(proactive, likingReasons);

    private void ShowLikingLabel()
    {
        likingLabel.Text = Affection.Emoji(liking, likingEmojis) + " " + liking;
        likingLabel.Visibility = showLiking ? Visibility.Visible : Visibility.Collapsed;
    }

    public ChatProfile Profile => profile;

    public string Nickname => mind.Nickname;

    public void SetName(string? text)
    {
        mind.SetName(text);
        ShowName();
    }

    private void ShowName()
    {
        title.Text = Nickname;
        input.PromptText = Nickname + PromptTail;
    }

    public void SetProactive(bool on) => proactive = on;

    /// <summary>머리말 오른쪽에 상대 고르기 목록을 띄운다. onPick 이 null 이면 숨긴다</summary>
    public void SetPartnerPicker(Action<ChatProfile>? onPick)
    {
        partnerPicker.Visibility = onPick != null ? Visibility.Visible : Visibility.Collapsed;
        pickerHandler = null;
        if (onPick == null)
            return;
        string Label(ChatProfile item) => item == profile ? Nickname : item.DisplayName;
        partnerPicker.CellFactory = (cell, item) => cell.Text = Label(item);
        partnerPicker.ButtonCellFactory = (cell, item) => cell.Text = item == null ? "" : Label(item);
        partnerPicker.SetItems(profile.Series.Members);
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
        replyClock.Stop();
        asking = false;
        HideWaiting();
        folding = false;
        queued = false;
    }

    public void SetTodoDesk(TodoDesk hands) => desk = hands;

    public void SetOnMadoka(Action<string> listener) => onMadoka = listener;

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
        if (attached != null || attachedFile != null)
        {
            DropAttached();
            return;
        }
        if (noteNext)
        {
            SetNoteNext(false);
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
        // 복사해둔 게 그림 · 문서면 입력칸에 글로 넣는 대신 올려둔다
        if (key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && editing == null)
        {
            var clip = Clipboard.GetDataObject();
            if (ImageIn(clip) is { } copied)
            {
                e.Handled = true;
                Attach(copied);
            }
            else if (FileIn(clip) is { } file)
            {
                e.Handled = true;
                AttachFile(file);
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
    /// 친 걸 말풍선 하나로 올린다. 상대는 바로 안 부르고, 내가 replyWaitMs 동안 더 안 치면 그때 부른다 (AskWhenQuiet).
    /// 상대가 말하는 중에 보낸 말은 다 말한 뒤에 답한다 (queued).
    /// </summary>
    private void Send()
    {
        if (editing != null)
        {
            FinishEdit();
            return;
        }
        var text = input.Text.Trim();
        var picture = attached != null;
        var document = attachedFile;
        if (text.Length == 0 && !picture && document == null)
            return;

        NoteInput();
        input.Clear();
        HideTodoBar();
        if (picture)
            AddImageLine();
        if (document != null)
            AddFileLine(document);
        if (text.Length > 0)
        {
            var note = mind.UseNotes && noteNext;
            SetNoteNext(false);
            var waitingAlready = ToldToWait;
            AddLine(text, true, Days.NowMs(), note);
            if (!waitingAlready && ToldToWait && Random.Shared.NextDouble() >= WaitAckSkipChance)
                AckWait(lines[^1]);
        }
        if (asking)
        {
            queued = true;
            return;
        }
        pending = true;
        AskWhenQuiet();
    }

    /// <summary>입력칸의 + 를 누르면 뜨는 메뉴</summary>
    private FxContextMenu PlusMenu()
    {
        var menu = new FxContextMenu(new FxMenuItem("📎 사진 파일", ChooseImage), new FxMenuItem("📄 문서 파일", ChooseFile));
        menu.AddClass("chat-menu");
        if (mind.UseNotes)
            menu.Items.Add(new FxMenuItem("💌 비밀 쪽지", () =>
            {
                SetNoteNext(true);
                FocusInput();
            }) { Disabled = editing != null });
        return menu;
    }

    private void SetNoteNext(bool on)
    {
        noteNext = on;
        noteBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── 답 뜸 ──

    /// <summary>
    /// 내가 뭔가 쳤다 — 답 뜸을 처음부터 다시 잰다. 아직 답을 못 받은 채 뜸보다 늦게 이어 친 거면 뜸을 늘린다.
    /// 상대 답이 올라온 뒤에 치는 건 답장이고, 길게 치다 멈칫하거나 기다려 달라고 한 동안은 어차피 기다려 주니 안 센다.
    /// </summary>
    private void NoteInput()
    {
        var now = Environment.TickCount64;
        if ((pending || queued) && !Holding)
            replyWaitMs = NextWait(replyWaitMs, now - lastInputAt);
        lastInputAt = now;
        if (replyClock.IsEnabled)
            AskWhenQuiet();
    }

    /// <summary>gapMs 만에 이어 쳤을 때의 새 뜸 — 3~5초면 5초로, 5~10초면 10초로. 줄지는 않는다</summary>
    internal static long NextWait(long wait, long gapMs) =>
        gapMs <= ReplyWaitMs || gapMs > ReplyWaitMaxMs ? wait
        : Math.Max(wait, gapMs <= ReplyWaitLongMs ? ReplyWaitLongMs : ReplyWaitMaxMs);

    /// <summary>마지막으로 친 때부터 replyWaitMs 가 지나면 답을 부른다</summary>
    private void AskWhenQuiet()
    {
        var left = replyWaitMs - (Environment.TickCount64 - lastInputAt);
        replyClock.Stop();
        replyClock.Interval = TimeSpan.FromMilliseconds(Math.Max(1, left));
        replyClock.Start();
    }

    private void AskIfQuiet()
    {
        if (pending && !asking && TypingLong)
        {
            replyClock.Interval = TimeSpan.FromMilliseconds(HoldCheckMs);
            return;
        }
        replyClock.Stop();
        RetryPending();
    }

    /// <summary>보고 있는 입력칸에 한 줄을 넘겨 치는 중인지 — 그동안은 상대가 말을 안 올린다</summary>
    private bool TypingLong => Reading && input.ViewportWidth > 0 && input.ExtentWidth > input.ViewportWidth;

    /// <summary>
    /// 내 마지막 말이 기다려 달라는 말인지 (WaitWord) — 내가 다음 말을 보낼 때까지 상대가 말을 안 올린다.
    /// 잊고 안 돌아오면 영영 조용하지 않게, 상대가 먼저 말 걸 때(NudgeAfterMs)가 되면 풀린다
    /// </summary>
    private bool ToldToWait
    {
        get
        {
            var mine = lines.FindLast(l => l.Mine && !l.Hidden);
            return mine != null && Days.NowMs() - mine.At < NudgeAfterMs && WaitWord.Is(mine.Text);
        }
    }

    private bool Holding => TypingLong || ToldToWait;

    /// <summary>
    /// 기다려 달라는 말(asked)에 "ㅇㅇ" 처럼 짧게 대답한다. 하던 얘기에 대한 답(pending)과는 따로 놀아서 그건 그대로 밀려 있다.
    /// 대답이 오기 전에 내가 다음 말을 보냈거나 길게 치고 있으면 안 올린다. 적어둔 대답(ChatProfile.WaitAcks) 중에 고르고,
    /// 성격문을 고쳐 쓴 상대만 그 말투로 답하게 LLM 을 부른다. 실패해도 그냥 조용히 기다린다
    /// </summary>
    private async void AckWait(ChatHistory.Line asked)
    {
        if (!llm.IsReady)
            return;
        var startedIn = era;
        string raw;
        try
        {
            var pause = Task.Delay(WaitAckMinMs);
            if (!mind.PersonaRewritten)
            {
                raw = WrittenAck();
            }
            else
            {
                var snapshot = mind.Recent();
                snapshot.Add(new LlmMessage(true, ChatMind.WaitAckGuide));
                var persona = mind.Persona();
                raw = await Task.Run(() => llm.Chat(persona, snapshot, replyMode));
            }
            await pause;
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[chat] 기다림 대답 실패: " + e.Message);
            return;
        }
        if (startedIn != era || TypingLong || lines.FindLast(l => l.Mine) != asked)
            return;
        var ack = ChatMind.StatusLine(HiddenMarks().Replace(raw ?? "", ""));
        if (ack.Length is > 0 and <= WaitAckMaxChars)
            AddLine(ack, false);
    }

    /// <summary>지난번 대답과는 다른 걸로 하나</summary>
    private string WrittenAck()
    {
        var all = profile.WaitAcks(liking < 0 || affection.WaryNow(Days.NowMs()) > 0);
        var last = lines.FindLast(l => !l.Mine && !l.Todo)?.Text;
        var fresh = all.Where(a => a != last && a != lastAck).ToList();
        return lastAck = fresh[Random.Shared.Next(fresh.Count)];
    }

    private string? lastAck;

    [GeneratedRegex(@"\[\[.*?\]\]", RegexOptions.Singleline)]
    private static partial Regex HiddenMarks();

    private void AddImageLine()
    {
        var path = attached;
        ShowAttached(null);
        AddLine(ChatPicture.Text, true, Days.NowMs(), false, path, null);
    }

    private void AddFileLine(ChatFile.Taken file)
    {
        ShowAttached(null);
        AddLine(ChatFile.LineText(file.Name), true, Days.NowMs(), false, null, file.Text, file.Path);
    }

    /// <summary>건네받은 것에 든 문서의 자리. 없으면 null</summary>
    private static string? FileIn(IDataObject? data)
    {
        try
        {
            return data != null && data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files
                ? ChatFile.First(files) : null;
        }
        catch (Exception)
        {
            return null;
        }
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

    private void ChooseFile()
    {
        var chooser = new Microsoft.Win32.OpenFileDialog { Title = "보낼 문서 고르기", Filter = ChatFile.Filter };
        if (chooser.ShowDialog(Window.GetWindow(this)) == true)
            AttachFile(chooser.FileName);
        FocusInput();
    }

    /// <summary>문서 사본을 남기고 입력칸 위에 올려둔다. 이미 올려둔 게 있으면 갈아끼운다</summary>
    private void AttachFile(string file)
    {
        try
        {
            var taken = ChatFile.Take(file, profile.PathOf(ChatFile.Dir));
            DropAttached();
            ShowAttached(null, taken);
            NoteInput();
        }
        catch (ChatFile.RefusedException e)
        {
            Toast.Show(e.Message);
        }
    }

    /// <summary>사진을 줄여 저장하고 입력칸 위에 올려둔다. 이미 올려둔 게 있으면 새 사진으로 갈아끼운다</summary>
    private void Attach(Func<BitmapSource?> source)
    {
        try
        {
            var path = ChatImage.Save(source(), profile.PathOf(ChatPicture.Dir));
            DropAttached();
            ShowAttached(path);
            NoteInput();
        }
        catch (Exception)
        {
            Toast.Show("이 그림은 못 읽겠어");
        }
    }

    private void DropAttached()
    {
        ChatImage.Delete(attached);
        ChatImage.Delete(attachedFile?.Path);
        ShowAttached(null);
    }

    private void ShowAttached(string? path, ChatFile.Taken? file = null)
    {
        attached = path;
        attachedFile = file;
        attachedName.Text = file == null ? "" : "📄 " + file.Name;
        attachedView.Visibility = path != null ? Visibility.Visible : Visibility.Collapsed;
        attachedView.Source = path == null ? null : FxImages.Load(Paths.Resolve(path), (int)(AttachThumb * 2));
        attachBar.Visibility = path != null || file != null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>입력칸이 포커스를 받을 때마다 — 못 보낸 내 말을 다시 던진다 (먼저 말 걸기는 포커스와 상관없이 시계가 고른다)</summary>
    private void OnFocus()
    {
        if (!replyClock.IsEnabled)
            RetryPending();
    }

    private void RetryPending()
    {
        if (pending && !asking && !ToldToWait)
            Ask();
    }

    /// <summary>최근 몇 줄과 접어둔 기억을 넘기고 답을 기다린다. 끼어든 말이 있으면 첫 말풍선을 그 말에 대한 답장으로</summary>
    private void Ask()
    {
        if (lines.Count == 0 || DescribeFirst() || FinishTodosFirst())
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
        Request(mind.Recent(), 0, false, null, target, WebPicture.Asked(mind.Unanswered(), mind.RecentTalk()), false,
            ChatPaper.Asked(lines, profile), profile.KeepsTodos && ChatTodo.MayWrite(mind.Unanswered(), mind.SaidBefore()));
    }

    // ── 말 듣고 할 일 적기 · 체크하기 (ChatTodo) ──

    /// <summary>체크할 것을 묻느라 답을 이보다 오래 붙들지는 않는다</summary>
    private const int FinishWaitMs = 5000;

    /// <summary>
    /// 새로 한 말에 할 일을 끝냈다는 말이 있을 수 있으면 그것부터 가려 체크하고 true. 다 하면 Ask 로 돌아와 답을 받는다 —
    /// 체크한 걸 상대가 알고 답하게
    /// </summary>
    private bool FinishTodosFirst()
    {
        if (!profile.KeepsTodos || asking || !llm.IsReady)
            return false;
        var since = Math.Max(todoCheckedAt, Days.DayStart(0) - 1);
        var fresh = new List<string>();
        for (var i = lines.Count - 1; i >= 0 && lines[i].Mine && lines[i].At > since; i--)
            if (lines[i].Image == null && lines[i].File == null && !lines[i].Hidden)
                fresh.Insert(0, lines[i].Text);
        if (fresh.Count == 0)
            return false;
        todoCheckedAt = lines[^1].At;
        var said = string.Join("\n", fresh);
        var before = mind.SaidBefore();
        if (!ChatTodo.MayFinish(said, before))
            return false;
        var open = todoItems().Where(t => t.Open).ToList();
        if (open.Count == 0)
            return false;
        asking = true;
        FinishTodos(open, said, before, era);
        return true;
    }

    private async void FinishTodos(List<TodoLine> open, string said, string before, int startedIn)
    {
        var picked = Task.Run(() =>
        {
            try
            {
                return ChatTodo.Finished(llm, open.Select(t => t.Content).ToList(), said, before);
            }
            catch (LlmException e)
            {
                System.Diagnostics.Debug.WriteLine("[chat] 끝낸 할 일 가리기 실패: " + e.Message);
                return new List<int>();
            }
        });
        await Task.WhenAny(picked, Task.Delay(FinishWaitMs));
        if (startedIn != era)
            return;
        if (picked.IsCompletedSuccessfully)
        {
            // asking 인 채로 체크해서, 할 일 칭찬이 따로 끼어들지 않고 이어질 답에서 한 번에 알아봐 주게 한다
            var done = picked.Result.Select(i => open[i]).Where(t => desk.Mark(t.Id, true)).ToList();
            if (done.Count > 0)
            {
                justDone.AddRange(done.Select(t => t.Content));
                ShowTodoBar("✅ " + string.Join(", ", done.Select(t => t.Content)) + " 완료", ("되돌리기", () =>
                {
                    foreach (var todo in done)
                    {
                        desk.Mark(todo.Id, false);
                        justDone.Remove(todo.Content);
                    }
                }));
            }
        }
        asking = false;
        queued = false;
        pending = true;
        AskWhenQuiet();
    }

    /// <summary>답에 달린 표시대로 할 일을 적고 고치고 빼고, 표시를 뗀 답을 돌려준다. editable 은 물을 때 보여준 목록. fallback 은 표시만 왔을 때 대신할 말</summary>
    private string? WriteTodos(string? raw, bool asked, List<TodoLine> editable, out string? fallback)
    {
        var edits = new List<ChatTodo.Edited>();
        cardNext = null;
        raw = ChatTodo.TakeEdits(raw, editable.Count, edits);
        var undo = new List<Action>();
        var notes = new List<string>();
        foreach (var edit in edits)
        {
            if (desk.Edit(editable[edit.Index].Id, edit) is not { } back)
                continue;
            undo.Add(back);
            // 부탁한 대로 다 바뀌진 않았을 수 있으니 (넘긴 마감 등) 고친 뒤의 것을 읽어 보여준다
            var was = editable[edit.Index];
            var now = todoItems().Find(t => t.Id == was.Id) ?? was;
            notes.Add(edit.Drop ? "🗑 " + was.Content + " 뺌" : "✏ " + now.Line.Replace("[ ] ", "") + " 고침");
        }
        if (edits.Count > undo.Count)
            notes.Add("⚠ " + (edits.Count - undo.Count) + "개는 못 바꿨어");
        var wanted = new List<ChatTodo.Written>();
        var text = ChatTodo.Take(raw, asked, wanted);
        fallback = undo.Count > 0 ? "바꿔뒀어요, 선생님." : wanted.Count > 0 ? "적어뒀어요, 선생님." : edits.Count > 0 ? "그건 못 바꿔요, 선생님." : null;
        var written = wanted.Select(w => (w.Content, w.Due, w.Watch, w.Gain, w.Loss, Id: desk.Write(w))).Where(w => w.Id != null).ToList();
        if (written.Count == 0 && notes.Count == 0)
            return text;
        var card = written.Count == 0 ? null : new TodoCard(written
            .Select(w => new ChatHistory.TodoNote { Id = w.Id!, Content = w.Content, Due = w.Due, Gain = w.Gain, Loss = w.Loss })
            .Select(n => desk.Find(n) ?? n).ToList());
        cardNext = card;
        var actions = new List<(string, Action)>();
        if (written.Find(w => w.Watch) is { Id: { } file })
            actions.Add(("지켜볼 파일 고르기", () => desk.PickFile(file)));
        if (undo.Count + written.Count > 0)
            actions.Add((undo.Count > 0 ? "되돌리기" : "빼기", () =>
            {
                written.ForEach(w => desk.Erase(w.Id!));
                DropCard(card);
                // 뺀 것들이 제자리로 가게 거꾸로
                for (var i = undo.Count - 1; i >= 0; i--)
                    undo[i]();
            }));
        if (written.Count > 0)
            notes.Add("📝 " + string.Join(", ", written.Select(w =>
            w.Content + (w.Due > 0 ? " (마감 " + Todo.TodoDue.Text(w.Due, DateTime.Now)
                + (w.Gain > 0 ? $", 호감도 +{w.Gain} / -{w.Loss}" : "") + ")" : ""))) + " 적어둠");
        ShowTodoBar(string.Join(" · ", notes), actions.ToArray());
        return text;
    }

    /// <summary>적은 걸 도로 뺐으면 카드도 거둔다 — 아직 안 올렸으면 안 올린다</summary>
    private void DropCard(TodoCard? card)
    {
        if (card == null)
            return;
        if (cardNext == card)
            cardNext = null;
        if (card.Line == null || !lines.Remove(card.Line))
            return;
        if (replyTo == card.Line)
            CancelReply();
        store.Save(lines);
        Render();
    }

    /// <summary>지켜보던 파일의 저장이 멎었을 때 다 했는지 묻는다 (정해둔 말이라 LLM 을 안 부른다). 지금 끼어들 때가 아니면 false</summary>
    public bool AskFileDone(string id, string content)
    {
        if (!profile.KeepsTodos || retired || asking || pending || queued || replyClock.IsEnabled || Silent || Holding)
            return false;
        AddLine(ChatTodo.AskFile(content), false);
        ShowTodoBar("📄 " + content, ("끝냈어", () =>
        {
            if (!desk.Mark(id, true))
                return;
            // 절반 · 다 끝낸 거면 칭찬이 따로 온다
            if (!asking)
                AddLine("수고하셨어요, 선생님!", false);
        }), ("아직", () => { }));
        return true;
    }

    /// <summary>입력칸 위 한 줄 — 단추를 누르거나 다음 말을 보내면 사라진다</summary>
    private void ShowTodoBar(string text, params (string Label, Action Do)[] actions)
    {
        todoBar.Children.Clear();
        var label = new FxLabel(text, "chat-reply-bar-text") { MaxWidth = double.MaxValue };
        FxBox.SetGrow(label, true);
        todoBar.Add(label);
        foreach (var (name, action) in actions)
        {
            var button = new FxButton(name, "chat-reply-cancel") { Focusable = false };
            button.Click += () =>
            {
                HideTodoBar();
                action();
            };
            todoBar.Add(button);
        }
        var close = new FxButton("✕", "chat-reply-cancel") { Focusable = false };
        close.Click += HideTodoBar;
        todoBar.Add(close);
        todoBar.Visibility = Visibility.Visible;
    }

    private void HideTodoBar() => todoBar.Visibility = Visibility.Collapsed;

    /// <summary>아직 안 읽은 사진 · PDF 가 있으면 그것부터 읽히고 true. 다 읽으면 Ask 로 돌아와 답을 받는다</summary>
    private bool DescribeFirst()
    {
        var target = lines.FirstOrDefault(l => (l.Image != null || l.File != null) && l.Caption == null);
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
            var file = Paths.Resolve(line.File ?? line.Image);
            caption = await Task.Run(() => !File.Exists(file) ? ""
                : line.File != null ? llm.ReadPdf(File.ReadAllBytes(file)) : llm.DescribeImage(File.ReadAllBytes(file)));
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[chat] 사진 · 문서 읽기 실패: " + e.Message);
            if (startedIn == era)
                SettleQueued();
            return;
        }
        if (startedIn != era)
            return;
        line.Caption = caption.Trim();
        if (line.File != null && line.Caption.Length == 0)
            Toast.Show("이 PDF 는 못 읽었어 (암호가 걸렸거나 깨졌을 수 있어)");
        store.Save(lines);
        asking = false;
        queued = false;
        AskWhenQuiet();
    }

    private void Request(List<LlmMessage> snapshot, long earlierMs, bool asNote, Action? onAnswered) =>
        Request(snapshot, earlierMs, asNote, onAnswered, null, false, true);

    /// <summary>
    /// 상대한테 넘기고 답을 말풍선으로 올리는 자리 — 내 말에 답하는 것도, 먼저 거는 것도 여기로 모인다.
    /// earlierMs 만큼 말풍선 시각을 앞당긴다. onAnswered 는 답이 실제로 왔을 때만.
    /// asNote 면 답 전체를 비밀 쪽지 한 장으로. picture · paper 면 이번 턴에만 사진 보내는 법 · 서류 만드는 법을 일러준다.
    /// cued 면 끝에 붙은 건 위젯이 끼워 넣은 안내라 할 일 목록을 안 찾는다.
    /// </summary>
    private async void Request(List<LlmMessage> snapshot, long earlierMs, bool asNote, Action? onAnswered,
        ChatHistory.Line? quote, bool picture, bool cued, bool paper = false, bool todo = false)
    {
        if (asking || snapshot.Count == 0 || !llm.IsReady || cued && ToldToWait)
            return;

        // 내 말에 답하려고 뜸 들이던 중에 딴 안내가 끼어들면, 그 답은 이 말이 끝난 뒤에
        if (cued && replyClock.IsEnabled)
        {
            replyClock.Stop();
            queued = true;
        }
        var saidAt = Days.NowMs() - earlierMs;
        var turn = mind.Prepare(snapshot, saidAt, asNote, picture, cued, paper, todo);
        var startedIn = era;
        asking = true;
        ShowWaiting();

        ChatMind.Answer answer;
        try
        {
            answer = await Task.Run(() => mind.Ask(llm, turn, replyMode));
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[chat] 답 실패: " + e.Message);
            if (startedIn == era)
                SettleQueued();
            return;
        }

        // 길게 치는 중이거나 기다려 달라고 했으면 — 상대가 먼저 거는 말은 다 칠 때까지 들고 있고, 내 말에 대한 답은 버리고 다 친 뒤에 새로 받는다
        while (cued && startedIn == era && Holding)
        {
            HideWaiting();
            await Task.Delay(HoldCheckMs);
        }
        var stale = !cued && Holding;
        if (startedIn != era || stale)
        {
            if (answer.Reply.Picture != null)
                ChatImage.Delete(answer.Reply.Picture.Path);
            ChatImage.Delete(answer.Paper.File?.Path);
            if (startedIn == era)
            {
                SettleQueued();
                pending = true;
                AskWhenQuiet();
            }
            return;
        }
        var at = Days.NowMs() - earlierMs;
        var text = WriteTodos(answer.Reply.Text, todo, turn.Editable, out var todoSaid);
        var (bubbles, note) = mind.Read(turn, answer, text, todoSaid, at);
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
        if (quote != null && lines.Contains(quote))
            quoteNext = quote;
        pictureNext = answer.Reply.Picture;
        paperNext = answer.Paper.File;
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

    /// <summary>
    /// 마지막으로 오간 말이 오래됐으면 상대가 먼저 한마디 건넨다 (파트너만, 하루 한 번). 시계가 1분마다 확률로 불러
    /// 포커스와 상관없이 아무 때나 온다. 먼저 건 말이 씹힌 채면 다음 번까지 1일 · 2일 · 4일 … (최대 7일) 기다린다
    /// </summary>
    private void MaybeNudge()
    {
        if (!proactive || asking || replyClock.IsEnabled || TypingLong || lines.Count == 0 || NudgedToday())
            return;
        var last = lines[^1];
        var idle = Days.NowMs() - Math.Max(last.At, talkedAt);
        if (idle < NudgeWait())
            return;
        DoNudge(last);
    }

    private long NudgeWait()
    {
        if (waitingAt == 0 || ignoredNudges == 0 && nudgedAt < waitingAt)
            return NudgeAfterMs;
        var days = 1L << Math.Min(ignoredNudges, 3);
        return Math.Min(NudgeBackoffMaxMs, days * 24 * HourMs);
    }

    private void DoNudge(ChatHistory.Line last)
    {
        var now = Days.NowMs();
        var read = ReadAll();
        // 내 말로 끊긴 자리는 하던 얘기를 안 들려준다 — 맥락 없이 제 얘기를 꺼내게
        var snapshot = last.Mine ? new List<LlmMessage>() : mind.Recent();
        var seenAt = waitReadAt > 0 ? waitReadAt : readAt;
        snapshot.Add(new LlmMessage(true, mind.NudgePrompt(now - last.At, last.Mine, read ? now - seenAt : -1)));
        var ignored = waitingAt > 0;
        Request(snapshot, 0, mind.UseNotes, () =>
        {
            nudgedAt = Days.NowMs();
            if (ignored)
                ignoredNudges++;
            StartWaiting();
            SavePresence();
        });
    }

    /// <summary>할 일을 끝내 칭찬할 때 (절반 · 다 끝냄 · 더 적은 것). 다른 답을 기다리는 중이면 건너뛴다</summary>
    public void PraiseTodo(string todo)
    {
        if (!proactive || asking || Silent)
            return;
        var snapshot = mind.Recent();
        snapshot.Add(new LlmMessage(true, mind.Fill(mind.PraiseGuide.Trim()).Replace("{할일}", todo)));
        Request(snapshot, 0, mind.UseNotes, null);
    }

    /// <summary>할 일을 내일로 미뤘을 때 비밀 쪽지로 혼낸다</summary>
    public void ScoldPostpone(string todo)
    {
        if (!proactive || asking || Silent)
            return;
        var snapshot = mind.Recent();
        snapshot.Add(new LlmMessage(true, ChatMind.TodoPostpone.Trim().Replace("{할일}", todo)));
        Request(snapshot, 0, true, null);
    }

    /// <summary>전날 못 끝내서 넘어온 할 일을 재촉한다 (하루 한 번)</summary>
    public void RemindTodos(DateOnly? day, List<string> todos)
    {
        if (!proactive || asking || Silent || day == null || todos.Count == 0 || Days.Iso(day.Value) == todoNaggedOn)
            return;
        var list = string.Join("\n", todos.Select(t => "- " + t));
        var snapshot = mind.Recent();
        snapshot.Add(new LlmMessage(true, mind.Fill(mind.TodoGuide.Trim()).Replace("{할일}", list)));
        Request(snapshot, 0, mind.UseNotes, () =>
        {
            todoNaggedOn = Days.Iso(day.Value);
            StartWaiting();
            SavePresence();
        });
    }

    private bool NudgedToday() => nudgedAt > 0 && Days.Local(nudgedAt).Date == DateTime.Now.Date;

    /// <summary>쪼개진 답을 한 덩어리씩 차례로 올린다. 다 올리고 나서야 asking 을 내리고 접기를 돌아본다</summary>
    private void Say(List<string> bubbles, int index, int startedIn, long earlierMs, bool note, long firstAt)
    {
        if (startedIn != era)
            return;

        HideWaiting();
        if (Holding)
        {
            After(HoldCheckMs, () => Say(bubbles, index, startedIn, earlierMs, note, firstAt));
            return;
        }
        AddLine(bubbles[index], false, index == 0 ? firstAt : Days.NowMs() - earlierMs, note);

        if (index + 1 >= bubbles.Count)
        {
            if (ChatMind.Asks(bubbles[index]))
                StartWaiting(lines[^1].At);
            if (pictureNext != null)
            {
                var picture = pictureNext;
                pictureNext = null;
                AddLine(ChatPicture.Text, false, Days.NowMs() - earlierMs, false, picture.Path, picture.Caption);
                lines[^1].PictureSearch = picture.Search;
                lines[^1].PictureSource = picture.Source;
                store.Save(lines);
            }
            if (paperNext != null)
            {
                var paper = paperNext;
                paperNext = null;
                AddLine(ChatFile.LineText(paper.Name), false, Days.NowMs() - earlierMs, false, null, paper.Text, paper.Path);
            }
            if (cardNext != null)
            {
                var card = cardNext;
                cardNext = null;
                AddLine(TodoCardText.TextOf(card.Todos), false, Days.NowMs() - earlierMs, false, null, null, null, card.Todos);
                card.Line = lines[^1];
            }
            asking = false;
            if (queued)
            {
                queued = false;
                pending = true;
                AskWhenQuiet();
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

    private void AddLine(string text, bool mine) => AddLine(text, mine, Days.NowMs(), false);

    private void AddLine(string text, bool mine, long at, bool note) => AddLine(text, mine, at, note, null, null);

    /// <summary>image 가 있으면 사진 한 장, file 이 있으면 문서 하나를 올리는 줄. caption 이 null 이면 아직 안 읽은 것. todos 가 있으면 할 일 카드</summary>
    private void AddLine(string text, bool mine, long at, bool note, string? image, string? caption, string? file = null, List<ChatHistory.TodoNote>? todos = null)
    {
        var line = new ChatHistory.Line(mine, text, at)
        {
            Note = note,
            Image = image,
            File = file,
            Caption = caption,
            Todo = todos != null,
            Todos = todos,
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
        if (mine)
            StopWaiting(line);
        lines.Add(line);
        store.Save(lines);
        talkedAt = Days.NowMs();
        SavePresence();
        Append(line);
        if (image != null || file != null || ChatSide.LinksIn(text).Count > 0)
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

    private static string Preview(string text, bool note) => note ? "💌 비밀 쪽지" : ChatMind.Shorten(text, ChatMind.ReplyHintChars);

    /// <summary>오래된 말이 쌓였으면 뒤에서 메모로 접는다 (화면엔 표시 없이)</summary>
    private async void MaybeFold()
    {
        if (folding || !llm.IsReady || mind.NextFold() is not { } fold)
            return;
        var startedIn = era;
        folding = true;
        string raw;
        try
        {
            raw = await Task.Run(() => fold.Ask(llm));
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
        mind.TakeFold(fold, raw);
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

    /// <summary>글 말풍선 — 주소는 눌러서 열 수 있게 (BubbleText). 지난 대화 창도 같이 쓴다.</summary>
    internal static FrameworkElement TextBubble(string text, bool mine, int theirsIndex, bool card = false)
    {
        return BubbleOf(BubbleText.Of(text), mine, theirsIndex, card);
    }

    /// <summary>child 를 담은 말풍선. card 면 상대가 말 대신 건넨 것(파일 · 할 일)이라 상대 말풍선보다 연하고, 마우스를 올리면 색이 바뀐다</summary>
    internal static FrameworkElement BubbleOf(UIElement child, bool mine, int theirsIndex, bool card)
    {
        var box = Css.Add(new Border { Child = child }, "chat-bubble", mine ? "chat-mine" : "chat-theirs");
        if (!mine)
            Css.Add(box, Theme.ChatCycleClass(theirsIndex));
        if (card)
            Css.Add(box, "chat-card");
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
        else if (line.File != null)
            label = ChatFileView.Bubble(line, theirsIndex);
        else if (line.Note)
            label = SecretNote.Bubble(line, Nickname, noteSingleClick, () =>
            {
                store.Save(lines);
                Render();
            });
        else if (line.Todo)
            label = TodoBubble.Bubble(line, theirsIndex, note => desk.Find(note), likingEmojis);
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
        if (!mine)
            chip.Cursor = Cursors.Hand;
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
            var stamp = at == null ? "" : at.Value.ToString("tt h:mm", ChatMind.korean);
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
            menu.Items.Add(ChatImage.OriginalItem(line.Image!, line.PictureSource));
        if (line.File != null)
            menu.Items.Add(new FxMenuItem("파일 열기", () => ChatFileView.Open(line.File)));
        if (line.Mine && !line.Note && line.Image == null && line.File == null)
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
        var dir = profile.PathOf(ChatPicture.Dir);
        var startedIn = era;
        WebPicture.Fetched? got;
        try
        {
            got = await Task.Run(() => WebPicture.Refetch(line.PictureSearch, profile, dir));
        }
        catch (Exception)
        {
            got = null;
        }
        refetching = false;
        if (got == null)
        {
            Toast.Show("다른 사진을 못 찾았어");
            return;
        }
        if (startedIn != era || !lines.Contains(line))
        {
            ChatImage.Delete(got.Path);
            return;
        }
        var old = line.Image;
        line.Image = got.Path;
        line.PictureSource = got.Source;
        store.Save(lines);
        ChatImage.Delete(old);
        Render();
        side.RefreshDrawer();
    }

    private void StartEdit(ChatHistory.Line line)
    {
        replyTo = null;
        editing = line;
        SetNoteNext(false);
        replyLabel.Text = "✎ 수정: " + Preview(line.Text, false);
        ShowReplyBar(true);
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
            input.Clear();
        }
        ShowReplyBar(false);
    }

    private void ShowReplyBar(bool show) => replyBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>날짜가 바뀌는 자리에 끼우는 구분선</summary>
    internal static FrameworkElement DateMark(DateOnly day)
    {
        var label = new FxLabel(day.ToDateTime(TimeOnly.MinValue).ToString("yyyy년 M월 d일 dddd", ChatMind.korean), "chat-date");
        return new FxHBox(label) { Alignment = Pos.Center, Padding = new Thickness(0, 6, 0, 2) };
    }

    /// <summary>맨 아래로 — 방금 넣은 말풍선의 높이가 잡힌 뒤에 내린다</summary>
    private void ScrollToBottom() => Dispatcher.BeginInvoke(() =>
    {
        scroll.UpdateLayout();
        scroll.ScrollToEnd();
    }, DispatcherPriority.Loaded);
}
