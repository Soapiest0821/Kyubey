using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Kyubey.Chat;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Llm;
using Kyubey.Todo;
using Kyubey.Ui;

namespace Kyubey.Goal;

/// <summary>
/// 왼쪽 화살표로 들어오는 생각 정리하기 화면 (Java 판 GoalPane 그대로).
/// ＋ 로 새로 만들 때 목표 쪼개기(트리, 파트너랑 쪼갤지) · 관계도(그래프) 중에 고른다.
/// 목표 쪼개기는 상대랑 짧게 말을 주고받으며 쪼갠다 — 상대한테는 오간 말 대신 지금 트리와 고른 칸을 보여준다.
/// 수다 화면과는 따로 논다 (호감도 · 기억을 안 건드린다). 목표는 여러 개를 두고 위쪽 목록에서 갈아탄다.
/// </summary>
public sealed class GoalPane : FxHBox
{
    private const double Pad = 16;
    private const double MascotGap = 8;
    private const double LogMin = 150;
    private const int TitleMax = 40;
    private const double FloatWidth = 220;
    private const double FloatGap = 10;
    private const double FloatTop = 28;
    private const double FloatLogHeight = 200;
    private const double FloatListRows = 1.5;
    private const double FloatRowGuess = 26;

    /// <summary>파트너한테 입히는 말투와 할 일. 답은 JSON 하나로 받는다. {이름} · {작품} · {말투} 는 지금 파트너 것으로 채운다</summary>
    public const string SystemPrompt = """
        너는 "{작품}"의 '{이름}'야. 지금은 사용자랑 큰 목표를 작은 단계로 쪼개서
        실제로 해낼 수 있게 돕는 중이야. {말투}.

        사용자 말과 함께 [지금 트리] 와 [고른 칸] 을 줄게. 대화 기록은 안 줘 — 트리가 곧 지금까지의 맥락이야.
        트리는 한 줄에 칸 하나, 들여쓰기가 깊이, 앞의 [n3] 같은 게 칸 id 야.
        ✓ 는 끝낸 칸, 📌 는 이미 할 일에 넣은 칸, 🎯 는 사용자가 말단으로 정한 칸 (더 안 쪼개고 바로 손댈 칸).

        반드시 JSON 객체 하나로만 답해. 코드블록(```)이나 다른 글은 붙이지 마.
        {"reply": "네가 할 말", "ops": [ ... ]}

        reply: 한두 문장. 마크다운 쓰지 마. 쪼갰으면 어떤 기준으로 나눴는지, 다음에 뭘 더 파면 좋을지 짧게.
        ops 에 쓸 수 있는 것:
        - {"op": "add", "parent": "칸 id", "items": ["하위 칸", ...]}  parent 밑에 새 칸을 붙인다
        - {"op": "rename", "id": "칸 id", "title": "새 이름"}
        - {"op": "remove", "id": "칸 id"}  밑의 칸까지 같이 지운다. n0 은 못 지운다
        - {"op": "done", "id": "칸 id", "done": true}
        - {"op": "todo", "ids": ["칸 id", ...]}  오늘 할 일에 넣는다. 사용자가 할 일/투두에 넣어 달라고 할 때만

        규칙:
        - 쪼갤 땐 3~6개로, 한 층은 같은 기준으로 겹치지 않게 (MECE).
        - 칸 이름은 아주 짧게 — 마인드맵 딱지라 가로 자리가 좁아. 한 단어, 길어야 10자 남짓.
          널리 쓰는 줄임말이 있으면 그걸 써 (프로그래밍 언어 → PL, 데이터베이스 → DB, 운영체제 → OS,
          자료구조 → DS, 알고리즘 → algo, 네트워크 → net, 보안 → sec, 아키텍처 → arch, 인증 → auth).
          줄임말이 없으면 핵심 낱말 하나로. 사용자가 쓰는 말(한/영)을 따라.
        - 이미 있는 칸과 겹치는 건 다시 만들지 마.
        - 어느 칸 얘기인지 말이 없으면 [고른 칸] 얘기로 알아들어.
        - 말이 칸 이름을 가리키면 (예: "security 더 쪼개줘") 트리에서 그 칸 id 를 찾아 써.
        - n0 이름이 사용자가 친 문장 그대로라 길면, 짧은 목표 이름으로 rename 해.
        - 이미 있는 칸 이름이 길면 짧게 rename 해도 돼.
        - 할 일에 넣을 땐 바로 손댈 수 있는 맨 끝 칸이 좋아. 너무 크면 먼저 더 쪼개자고 해.
        - 트리를 안 바꿀 말이면 ops 는 빈 배열.

        """;

    /// <summary>칸 메모 자동 생성</summary>
    public const string NoteSystem = """
        너는 "{작품}"의 '{이름}'야. 사용자가 큰 목표를 작은 단계로 쪼갠 마인드맵에서
        칸 하나에 붙일 메모를 써 줘. {말투}.

        [지금 트리] 와 [메모 칸] 을 줄게. 트리는 한 줄에 칸 하나, 들여쓰기가 깊이야.
        메모에는 그 칸이 전체 목표에서 무슨 뜻인지, 어떻게 손대면 좋을지를 두세 문장으로 적어.
        메모 글만 답해. 마크다운이나 따옴표, 머리말은 붙이지 마.

        """;

    /// <summary>말단 칸을 파트너한테 물을 때</summary>
    public const string LeafSystem = """
        너는 "{작품}"의 '{이름}'야. 사용자가 큰 목표를 작은 단계로 쪼갠 마인드맵에서
        더 쪼개지 않고 바로 손댈 맨 끝 칸 하나를 물어봤어. {말투}.

        [지금 트리] 와 [물어본 칸] 을 줄게. 트리는 한 줄에 칸 하나, 들여쓰기가 깊이야.
        그 칸이 뭔지 (칸 이름이 줄임말이면 풀어서), 전체 목표에서 왜 필요한지, 오늘 어떻게 첫 손을 대면 좋을지
        서너 문장으로 설명해 줘. 이 칸은 사용자 할 일에 들어가.
        설명 글만 답해. 마크다운이나 따옴표, 머리말은 붙이지 마.

        """;

    private readonly ILlmClient llm;
    private readonly GoalStore store;
    private readonly TodoStore todoStore = new();
    private readonly Action onExit;
    private readonly Action onTodo;

    /// <summary>펴진 채 Esc — 전체화면을 풀지는 Main 이 설정대로 정한다. 풀었으면 true</summary>
    public Func<bool> OnEscFull { get; set; }

    private readonly GoalStore.Book book;
    private GoalStore.Goal? current;

    private readonly FxComboBox<GoalStore.Goal> picker = new("goal-picker");
    private readonly GoalMap map;
    private readonly GraphMap graph;
    private readonly FxToggleButton freeMode = new("자유 그래프", "graph-mode-button") { Focusable = false };
    private readonly FxToggleButton rootMode = new("루트부터", "graph-mode-button") { Focusable = false };
    private readonly FxHBox modeBar;
    private FxContextMenu? shownBoardMenu;
    private readonly FxLabel emptyHint = new("", "goal-empty") { WrapText = true, IsHitTestVisible = false };
    private readonly FxVBox log = new(6);
    private readonly FxScroll logScroll;
    private readonly FxTextField input = new("", "chat-input");
    private readonly FxLabel status = new("", "goal-status") { WrapText = true };
    private readonly FxVBox side;
    private readonly FxHBox headerRow;
    private readonly FxStack mapBox;
    private readonly ExpandCorner corner;
    private readonly FloatingPanel floating = new(FloatWidth, new Thickness(0, FloatTop, FloatGap, FloatGap));
    private readonly FxListView<GoalStore.Goal> goalList = new("notepad-list", "float-list");
    private readonly FloatBody floatBody;

    private Thickness reserved = new(20, Pad, 20, Pad);
    private bool expanded;

    /// <summary>크게 펴고 접을 때 — Main 이 그동안 마도카 그림을 치운다</summary>
    public Action<bool> OnExpand { get; set; } = _ => { };

    private bool syncing;
    private bool asking;
    private GoalStore.Node? moving;
    private readonly FxHBox moveBar;
    private readonly FxLabel moveHint = new("", "goal-move-hint");

    /// <summary>칸을 끝냄 · 안 끝냄으로 바꿨을 때 그 칸에서 내려간 할 일도 맞춘다 (Main 이 TodoPane.FinishGoal 로)</summary>
    public Action<string, List<string>, bool> TodoSync { get; set; } = (_, _, _) => { };

    /// <summary>상대가 칸을 쪼개 줬을 때 — 목표 id, 칸 id, 알림 제목, 알림 글</summary>
    public Action<string, string, string, string> OnSplit { get; set; } = (_, _, _, _) => { };

    public bool Showing(string goalId) => current != null && current.Id == goalId;

    private static readonly GoalStore.Goal Trees = new();
    private static readonly GoalStore.Goal Graphs = new();
    private static readonly GoalStore.Goal NewRow = new();

    public GoalPane(ILlmClient llm, GoalStore store, Action onExit, Action onTodo) : base(10)
    {
        this.llm = llm;
        this.store = store;
        this.onExit = onExit;
        this.onTodo = onTodo;
        book = store.Load();
        corner = new ExpandCorner(() => SetExpanded(!expanded));
        map = new GoalMap(Menu, Save, OpenNote);
        graph = new GraphMap(GraphMenu, LinkMenu, Save, OpenNote, Connect, SproutGraphNode);
        logScroll = new FxScroll(log, "chat-scroll") { FitToWidth = true };
        floatBody = new FloatBody(this);
        OnEscFull = () =>
        {
            if (!expanded)
                return false;
            SetExpanded(false);
            return true;
        };

        Padding = reserved;

        var header = new FxLabel("🌱 생각 정리하기", "goal-header");

        picker.Focusable = false;
        picker.PromptText = "새 목표";
        picker.MaxWidth = 220;
        picker.CellFactory = (cell, goal) => GoalCell(cell, goal, false, null);
        picker.ButtonCellFactory = (cell, goal) =>
        {
            if (goal == null)
                cell.Text = "새 목표";
            else
                GoalCell(cell, goal, true, null);
        };
        picker.ValueChanged += picked =>
        {
            if (syncing || picked == null || picked == current)
                return;
            if (IsGroup(picked))
            {
                Dispatcher.BeginInvoke(SyncPicker);
                return;
            }
            Open(picked);
        };

        var add = new FxButton("＋", "goal-new") { Focusable = false };
        add.Click += () => StartNewDialog("");
        headerRow = new FxHBox(8, header, FxRegion.Spacer(), picker, add) { Alignment = Pos.CenterLeft };

        map.PreviewKeyDown += MapKey;
        // 칸 밖 빈 데를 오른쪽 클릭하면 — 칸은 자기 메뉴가 먼저 받는다
        map.MouseRightButtonUp += (_, e) =>
        {
            if (e.Handled)
                return;
            e.Handled = true;
            new FxContextMenu(corner.MenuItem()).ShowAtMouse(map);
        };
        graph.PreviewKeyDown += GraphKey;
        // 한글 모드여도 판에선 N · T 같은 맨손 키가 먹게
        InputMethod.SetIsInputMethodEnabled(map, false);
        InputMethod.SetIsInputMethodEnabled(graph, false);
        graph.Visibility = Visibility.Collapsed;
        graph.MouseRightButtonUp += (_, e) =>
        {
            if (!IsGraph || e.Handled)
                return;
            e.Handled = true;
            shownBoardMenu?.Hide();
            shownBoardMenu = GraphBoardMenu();
            shownBoardMenu.ShowAtMouse(graph);
        };
        // F11 은 이 화면 어디서든
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11)
            {
                e.Handled = true;
                SetExpanded(!expanded);
            }
        };

        var moveOk = new FxButton("확인", "dialog-button-primary") { Focusable = false };
        moveOk.Click += ConfirmMove;
        var moveCancel = new FxButton("취소", "dialog-button") { Focusable = false };
        moveCancel.Click += CancelMove;
        moveBar = Css.Add(new FxHBox(8, moveHint, moveOk, moveCancel) { Alignment = Pos.Center }, "goal-move-bar");
        moveBar.Visibility = Visibility.Collapsed;
        FxStack.SetAlignment(moveBar, Pos.BottomCenter);
        moveBar.Margin = new Thickness(10, 0, 10, 10);
        foreach (var mode in new[] { freeMode, rootMode })
        {
            mode.Group = null;
            mode.AllowDeselect = false;
            var root = mode == rootMode;
            mode.Click += () => SetLayered(root);
            mode.MaxWidth = double.MaxValue;
            FxBox.SetGrow(mode, true);
        }
        modeBar = Css.Add(new FxHBox(freeMode, rootMode), "graph-mode");
        modeBar.Visibility = Visibility.Collapsed;
        FxStack.SetAlignment(modeBar, Pos.TopLeft);
        modeBar.Margin = new Thickness(8, 8, 0, 0);
        FxStack.SetAlignment(emptyHint, Pos.Center);
        mapBox = new FxStack(map, graph, emptyHint, moveBar, modeBar, corner);
        FxBox.SetGrow(mapBox, true);

        log.Padding = new Thickness(2, 2, 4, 2);
        FxBox.SetGrow(logScroll, true);
        log.SizeChanged += (_, _) => logScroll.ScrollToEnd();

        goalList.Placeholder = new FxLabel("목표가 없어");
        goalList.CellFactory = (cell, goal) => GoalCell(cell, goal, false, () => StartNewDialog(""));
        goalList.Focusable = false;
        goalList.SelectionChanged += (_, _) =>
        {
            if (syncing || goalList.Selected is not { } picked || picked == current)
                return;
            if (IsGroup(picked) || picked == NewRow)
            {
                Dispatcher.BeginInvoke(SyncPicker);
                return;
            }
            Open(picked);
            Dispatcher.BeginInvoke(() => View.Focus());
        };
        floatBody.Children.Add(goalList);

        RefreshPartner();
        input.PreviewKeyDown += InputKey;

        var main = new FxVBox(8, headerRow, mapBox, input, status) { MinWidth = 0 };
        FxBox.SetGrow(main, true);

        side = new FxVBox(logScroll) { Width = LogMin, MinWidth = LogMin };
        Add(main, side);

        var last = book.Goals.LastOrDefault(g => g.Id == book.Current);
        if (last != null)
            Open(last);
        else
            StartNew();
    }

    /// <summary>지금 화면의 입력칸 — Main 이 창을 다시 띄울 때 여기로 포커스를 돌려준다</summary>
    public FxTextField Input => input;

    /// <summary>마도카가 선 오른쪽 세로줄을 말 칸 자리로 쓴다</summary>
    public void ReserveRight(double width, double height, double margin)
    {
        reserved = new Thickness(20, Pad, margin, Pad);
        if (!expanded)
            Padding = reserved;
        var w = Math.Max(LogMin, width);
        side.Width = w;
        side.MinWidth = w;
        side.MaxWidth = w;
        side.Padding = new Thickness(0, 0, 0, Math.Max(0, margin + height + MascotGap - Pad));
    }

    /// <summary>node 가 목표 맵 안에 있는지 — 맵에선 맨손 ←/→ 가 옆 칸 옮기기라 Main 이 비켜준다</summary>
    public bool InMap(DependencyObject? node) => map.Contains(node) || graph.Contains(node);

    public bool IsExpanded => expanded;

    /// <summary>맵을 화면 가득 펴거나 접는다. 펴면 머릿줄 · 입력칸 · 오른쪽 세로줄을 걷고 말 칸은 맵 안에 띄운다</summary>
    public void SetExpanded(bool on)
    {
        if (expanded == on)
            return;
        expanded = on;
        foreach (UIElement node in new UIElement[] { headerRow, input, status, side })
            node.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (on)
        {
            side.Children.Remove(logScroll);
            floatBody.Children.Remove(logScroll);
            floatBody.Children.Add(logScroll);
            mapBox.Children.Remove(modeBar);
            floatBody.Children.Insert(0, modeBar);
            modeBar.Margin = new Thickness(0);
            modeBar.HorizontalAlignment = HorizontalAlignment.Stretch;
            floating.SetContent(floatBody);
            floating.ResetPosition();
            mapBox.Children.Add(floating);
            System.Windows.Controls.Panel.SetZIndex(corner, 10);
            Padding = new Thickness(Pad);
        }
        else
        {
            mapBox.Children.Remove(floating);
            floating.SetContent(new FxRegion());
            floatBody.Children.Remove(logScroll);
            floatBody.Children.Remove(modeBar);
            modeBar.HorizontalAlignment = HorizontalAlignment.Left;
            modeBar.Margin = new Thickness(8, 8, 0, 0);
            mapBox.Children.Insert(mapBox.Children.IndexOf(corner), modeBar);
            if (!side.Children.Contains(logScroll))
                side.Add(logScroll);
            Padding = reserved;
        }
        SyncFloatLog();
        var rim = on ? FloatWidth + FloatGap : 0;
        map.SetRim(rim);
        graph.SetRim(rim);
        logScroll.ScrollToEnd();
        corner.SetExpanded(on);
        OnExpand(on);
        if (on)
            Dispatcher.BeginInvoke(() => View.Focus(), DispatcherPriority.Loaded);
        else
            Dispatcher.BeginInvoke(() => input.Focus(), DispatcherPriority.Loaded);
    }

    /// <summary>띄운 판의 말 칸은 파트너랑 같이 쓰는 목표이거나 오간 말이 남아 있을 때만</summary>
    private void SyncFloatLog()
    {
        var show = !expanded || (current != null && (current.UsesLlm || current.Log.Count > 0));
        logScroll.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        floatBody.InvalidateArrange();
    }

    /// <summary>띄운 판 안 — 목표 목록 위, 말 칸 아래. 높이 나누기는 Java 판 layoutFloatBody 그대로</summary>
    private sealed class FloatBody : System.Windows.Controls.Panel
    {
        private const double Gap = 4;
        private readonly GoalPane pane;

        public FloatBody(GoalPane pane) => this.pane = pane;

        private IEnumerable<UIElement> Kids => InternalChildren.Cast<UIElement>().Where(k => k.Visibility != Visibility.Collapsed);

        protected override Size MeasureOverride(Size available)
        {
            var w = double.IsInfinity(available.Width) ? FloatWidth : available.Width;
            foreach (var kid in Kids)
                kid.Measure(new Size(w, double.PositiveInfinity));
            return new Size(w, double.IsInfinity(available.Height) ? Kids.Sum(k => k.DesiredSize.Height) : available.Height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            var kids = Kids.ToList();
            var w = final.Width;
            var h = final.Height;
            var others = Gap * Math.Max(0, kids.Count - 1);
            foreach (var kid in kids)
            {
                if (kid != pane.goalList && kid != pane.logScroll)
                    others += Math.Ceiling(kid.DesiredSize.Height);
            }
            var room = Math.Max(0, h - others);
            var listH = room;
            double logH = 0;
            if (pane.logScroll.Visibility == Visibility.Visible)
            {
                var full = pane.FloatListFull();
                var min = Math.Min(pane.FloatListMin(), full);
                logH = Math.Max(0, Math.Min(FloatLogHeight, room - min));
                listH = room - logH;
                if (listH > full)
                {
                    listH = full;
                    logH = room - full;
                }
            }
            double y = 0;
            foreach (var kid in kids)
            {
                var kh = kid == pane.goalList ? listH : kid == pane.logScroll ? logH : Math.Ceiling(kid.DesiredSize.Height);
                kid.Arrange(new Rect(0, y, w, kh));
                y += kh + Gap;
            }
            return final;
        }
    }

    private double FloatListMin() => ListInsets() + RowHeight() * FloatListRows;

    private double FloatListFull() => ListInsets() + goalList.Items.Count * RowHeight();

    private double ListInsets() => goalList.Padding.Top + goalList.Padding.Bottom + goalList.BorderThickness.Top + goalList.BorderThickness.Bottom;

    private double RowHeight()
    {
        var cell = goalList.Cells().FirstOrDefault(c => c.ActualHeight > 0);
        return cell?.ActualHeight ?? FloatRowGuess;
    }

    /// <summary>지금 목표를 그리는 판</summary>
    private UIElement View => IsGraph ? graph : map;

    private bool IsGraph => current is { IsGraph: true };

    private bool UsesLlm => current == null ? llm.IsReady : current.UsesLlm;

    /// <summary>기본 화면에서 ← 로 들어올 때. 치던 말이 있으면 들고 들어온다</summary>
    public void EnterWith(string? carriedText)
    {
        input.Text = carriedText ?? "";
        input.End();
        CancelMove();
        RefreshPartner();
        ShowDefaultStatus();
        Dispatcher.BeginInvoke(() => input.Focus(), DispatcherPriority.Loaded);
    }

    // ── 키 ──

    private static Key KeyOf(KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;

    private static bool Alt => Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);

    private void InputKey(object sender, KeyEventArgs e)
    {
        var code = KeyOf(e);
        var composing = e.Key == Key.ImeProcessed;
        if (moving != null && (code == Key.Enter || code == Key.Escape))
        {
            e.Handled = true;
            if (code == Key.Enter)
                ConfirmMove();
            else
                CancelMove();
            return;
        }
        if (code == Key.Escape && !composing)
        {
            e.Handled = true;
            if (!OnEscFull())
                onExit();
            return;
        }
        if (code == Key.Right && (Alt || input.Text.Length == 0) && !composing)
        {
            e.Handled = true;
            onExit();
            return;
        }
        if ((code == Key.Up || code == Key.Down) && Alt)
        {
            e.Handled = true;
            SwitchGoal(code == Key.Up ? -1 : 1);
            return;
        }
        if (code is Key.Up or Key.Down)
        {
            e.Handled = true;
            MoveSelection(code == Key.Up ? -1 : 1);
            return;
        }
        if (code == Key.Enter)
        {
            e.Handled = true;
            // 한글을 조합하던 중이면 조합이 끝난 글자로
            Dispatcher.BeginInvoke(SubmitInput, DispatcherPriority.Input);
        }
    }

    private void SubmitInput()
    {
        var text = input.Text.Trim();
        if (IsGraph)
        {
            if (text.Length > 0 && AddGraphNode(graph.Selected, text, false) != null)
                input.Clear();
        }
        else if (current is { UsesLlm: false })
        {
            if (text.Length == 0)
                AddChild(Selected);
            else if (AddChildTitled(Selected, text, false))
                input.Clear();
        }
        else if (current == null && !llm.IsReady)
        {
            if (text.Length > 0)
                StartNewDialog(text);
        }
        else if (text.Length == 0)
            Split(Selected);
        else if (!Obey(text))
            Send(text);
    }

    /// <summary>뜻이 뻔한 명령(GoalCommand)이면 파트너한테 안 묻고 바로 한다. 아니면 false</summary>
    private bool Obey(string text)
    {
        if (asking || current is not { UsesLlm: true } goal)
            return false;
        var command = GoalCommand.Parse(text, Nodes(goal.Root).Select(n => (n.Id, n.Title)));
        var node = command == null ? null : command.NodeId == null ? Selected : goal.Find(command.NodeId);
        // 맨 위 칸은 이름만 바꾼다 — 통째로 끝내거나 지우는 건 파트너가 말뜻을 보고
        if (node == null || node == goal.Root && command!.What != GoalCommand.Act.Rename)
            return false;
        switch (command!.What)
        {
            case GoalCommand.Act.Done:
            case GoalCommand.Act.Undone:
                var done = command.What == GoalCommand.Act.Done;
                var already = node.Done == done;
                if (!already)
                    ToggleDone(node);
                ShowStatus("「" + node.Title + "」 칸은 " + (already ? done ? "벌써 끝냈어!" : "아직 안 끝낸 칸이야" : done ? "끝낸 걸로 해뒀어!" : "안 끝낸 걸로 돌려놨어!"), false);
                break;
            case GoalCommand.Act.Remove:
                Remove(node);
                if (goal.Find(node.Id) != null)
                    return true; // 안 지우기로 했으면 친 말은 남겨둔다
                ShowStatus("「" + node.Title + "」 칸을 지웠어!", false);
                break;
            case GoalCommand.Act.Rename:
                var before = node.Title;
                if (!RenameTo(node, command.Title!))
                    return true;
                ShowStatus("「" + before + "」 → 「" + node.Title + "」 이름 바꿔뒀어!", false);
                break;
        }
        input.Clear();
        return true;
    }

    private static IEnumerable<GoalStore.Node> Nodes(GoalStore.Node node) => node.Children.SelectMany(Nodes).Prepend(node);

    private void MapKey(object sender, KeyEventArgs e)
    {
        var node = Selected;
        var code = KeyOf(e);
        if (moving != null)
        {
            switch (code)
            {
                case Key.Enter: ConfirmMove(); break;
                case Key.Escape: CancelMove(); break;
                default: return;
            }
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Alt)
            return;
        switch (code)
        {
            case Key.Escape:
                if (!OnEscFull())
                    onExit();
                break;
            case Key.Enter: Split(node); break;
            case Key.Space: ToggleDone(node); break;
            case Key.T: ToggleTodo(node); break;
            case Key.F: map.ToggleFold(node); break;
            case Key.N:
            case Key.Insert: AddChild(node); break;
            case Key.F2:
            case Key.E:
            case Key.R: Rename(node); break;
            case Key.L: LeafKey(node); break;
            case Key.M: StartMove(node); break;
            case Key.Delete:
            case Key.Back: Remove(node); break;
            default: return;
        }
        e.Handled = true;
    }

    private void GraphKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Alt)
            return;
        if (graph.SelectedLink is { } link && LinkKey(e, link))
            return;
        var node = graph.Selected;
        switch (KeyOf(e))
        {
            case Key.Escape:
                if (node != null)
                    graph.Select(null);
                else if (!OnEscFull())
                    onExit();
                break;
            case Key.N:
            case Key.Insert: AddGraphNode(node); break;
            case Key.Space: ToggleDone(node); break;
            case Key.F2:
            case Key.E:
            case Key.R: Rename(node); break;
            case Key.Delete:
            case Key.Back: Remove(node); break;
            default: return;
        }
        e.Handled = true;
    }

    private bool LinkKey(KeyEventArgs e, GoalStore.Link link)
    {
        switch (KeyOf(e))
        {
            case Key.Escape: graph.Select(null); break;
            case Key.E:
            case Key.R:
                if (current!.Directed)
                    FlipLink(link);
                else
                    ShowStatus("방향 없는 연결이야", false);
                break;
            case Key.Delete:
            case Key.Back: RemoveLink(link); break;
            default: return false;
        }
        e.Handled = true;
        return true;
    }

    private void MoveSelection(int step)
    {
        if (current == null)
            return;
        var order = IsGraph ? graph.Order() : map.Order();
        if (order.Count == 0)
            return;
        var row = Selected == null ? -1 : order.IndexOf(Selected);
        var next = row < 0 ? 0 : Math.Max(0, Math.Min(order.Count - 1, row + step));
        if (IsGraph)
            graph.Select(order[next]);
        else
            map.Select(order[next]);
    }

    private void SwitchGoal(int step)
    {
        if (book.Goals.Count == 0)
            return;
        var at = current == null ? (step > 0 ? -1 : book.Goals.Count) : book.Goals.IndexOf(current);
        var next = ((at + step) % book.Goals.Count + book.Goals.Count) % book.Goals.Count;
        Open(book.Goals[next]);
    }

    // ── 목표 갈아타기 ──

    private void Open(GoalStore.Goal goal)
    {
        CancelMove();
        current = goal;
        book.Current = goal.Id;
        Save();
        SyncPicker();
        RenderTree(goal.IsGraph ? null : goal.Root.Id);
        RenderLog();
        RefreshPartner();
        ShowDefaultStatus();
    }

    /// <summary>새 목표를 세울 자리로. 목표는 첫 말을 보낼 때 생긴다</summary>
    private void StartNew()
    {
        CancelMove();
        current = null;
        book.Current = null;
        Save();
        SyncPicker();
        RenderTree(null);
        RenderLog();
        RefreshPartner();
        ShowDefaultStatus();
        Dispatcher.BeginInvoke(() => input.Focus(), DispatcherPriority.Loaded);
    }

    private Window? Owner => Window.GetWindow(this);

    /// <summary>＋ — 이름과 종류를 고르는 창을 띄워 새로 만든다</summary>
    private void StartNewDialog(string initial)
    {
        var choice = GoalKindDialog.Show(Owner, initial, llm.IsReady, SplitWithPartner());
        if (choice == null)
            return;
        var goal = GoalStore.NewGoal(choice.Title, choice.Kind, choice.Llm, choice.Directed);
        book.Goals.Insert(0, goal);
        input.Clear();
        Open(goal);
        if (!book.GuideOff.Contains(choice.Kind) && GoalGuideDialog.Show(Owner, choice.Kind, goal.Llm, goal.Directed, PartnerWith()))
        {
            book.GuideOff.Add(choice.Kind);
            Save();
        }
        if (expanded)
            Dispatcher.BeginInvoke(() => View.Focus());
        else
            Dispatcher.BeginInvoke(() => input.Focus());
    }

    private void SyncPicker()
    {
        syncing = true;
        var grouped = Grouped();
        picker.SetItems(grouped);
        picker.Value = current;
        goalList.SetAll(grouped.Append(NewRow));
        if (current == null)
            goalList.SelectedIndex = -1;
        else
        {
            goalList.SelectedItem = current;
            goalList.ScrollIntoView(current);
        }
        syncing = false;
        SyncFloatLog();
    }

    private List<GoalStore.Goal> Grouped()
    {
        var trees = book.Goals.Where(g => !g.IsGraph).ToList();
        var graphs = book.Goals.Where(g => g.IsGraph).ToList();
        var output = new List<GoalStore.Goal>();
        if (trees.Count > 0)
        {
            output.Add(Trees);
            output.AddRange(trees);
        }
        if (graphs.Count > 0)
        {
            output.Add(Graphs);
            output.AddRange(graphs);
        }
        return output;
    }

    private static bool IsGroup(GoalStore.Goal goal) => goal == Trees || goal == Graphs;

    // ── 그리기 ──

    private void RenderTree(string? selectId)
    {
        emptyHint.Visibility = current == null ? Visibility.Visible : Visibility.Collapsed;
        var isGraph = IsGraph;
        map.Visibility = isGraph ? Visibility.Collapsed : Visibility.Visible;
        graph.Visibility = isGraph ? Visibility.Visible : Visibility.Collapsed;
        map.Show(isGraph ? null : current, selectId);
        graph.Show(isGraph ? current : null, selectId);
        SyncMode();
    }

    private void SyncMode()
    {
        var isGraph = IsGraph;
        modeBar.Visibility = isGraph ? Visibility.Visible : Visibility.Collapsed;
        freeMode.SetSelectedQuiet(isGraph && !current!.Layered);
        rootMode.SetSelectedQuiet(isGraph && current!.Layered);
    }

    private void SetLayered(bool on)
    {
        if (!IsGraph)
            return;
        if (current!.Layered != on)
        {
            current.Layered = on;
            Save();
            graph.Refresh();
        }
        SyncMode();
        graph.Focus();
    }

    private void RefreshView()
    {
        if (IsGraph)
            graph.Refresh();
        else
            map.Refresh();
    }

    private void RenderLog()
    {
        log.Children.Clear();
        if (current == null)
            return;
        foreach (var line in current.Log)
            log.Add(Bubble(line, log.Children.Count));
    }

    private FxHBox Bubble(GoalStore.Line line, int index)
    {
        var text = new FxLabel(line.Text, "chat-bubble", "goal-bubble", line.Mine ? "chat-mine" : "chat-theirs") { WrapText = true };
        if (!line.Mine)
            Css.Add(text, Theme.CycleClass(index / 2));
        text.MaxWidth = double.MaxValue;
        text.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            BubbleMenu(line).ShowAtMouse(text);
        };
        return new FxHBox(text)
        {
            Alignment = line.Mine ? Pos.CenterRight : Pos.CenterLeft,
            Padding = line.Mine ? new Thickness(18, 0, 0, 0) : new Thickness(0, 0, 18, 0),
        };
    }

    /// <summary>말풍선 오른쪽 클릭 메뉴 — 복사 · 지우기 (지워도 상대가 아는 트리는 그대로)</summary>
    private FxContextMenu BubbleMenu(GoalStore.Line line) => new(
        new FxMenuItem("복사", () =>
        {
            Clipboard.SetText(line.Text);
            ShowStatus("복사했어!", false);
        }),
        new FxMenuItem("지우기", () => RemoveLine(line)));

    private void RemoveLine(GoalStore.Line line)
    {
        if (current == null || !current.Log.Remove(line))
            return;
        Save();
        RenderLog();
    }

    private void AddLine(GoalStore.Goal goal, bool mine, string text)
    {
        var line = GoalStore.NewLine(mine, text);
        goal.Log.Add(line);
        if (goal == current)
            log.Add(Bubble(line, log.Children.Count));
    }

    private GoalStore.Node? Selected => IsGraph ? graph.Selected : map.Selected;

    // ── 손으로 하는 것 ──

    private void Split(GoalStore.Node? node)
    {
        if (node == null)
            return;
        if (!UsesLlm)
        {
            AddChild(node);
            return;
        }
        if (node.Leaf)
        {
            ShowStatus("말단 칸은 더 안 쪼개. 말단을 풀거나 " + PartnerName() + "한테 물어봐", false);
            return;
        }
        Send(node.Title, "「" + node.Title + "」 쪼개줘");
    }

    private void ToggleDone(GoalStore.Node? node)
    {
        if (node == null)
            return;
        var done = !node.Done;
        if (IsGraph)
        {
            node.Done = done;
            Save();
            graph.Refresh();
            return;
        }
        var changed = SetDone(node, done);
        Save();
        map.Refresh();
        SyncTodos(current, changed, done);
    }

    /// <summary>할 일에서 목표 맵에서 내려온 걸 체크하거나 풀었을 때 — 그 칸도 끝냄 · 안 끝냄으로</summary>
    public void MarkDone(string goalId, string nodeId, bool done)
    {
        var goal = book.Goals.FirstOrDefault(g => g.Id == goalId);
        if (goal?.Find(nodeId) is not { } node || node.Done == done)
            return;
        var changed = SetDone(node, done);
        Save();
        if (goal == current)
            map.Refresh();
        SyncTodos(goal, changed, done);
    }

    private void SyncTodos(GoalStore.Goal? goal, List<GoalStore.Node> nodes, bool done)
    {
        if (goal == null || nodes.Count == 0)
            return;
        var ids = new List<string>();
        foreach (var node in nodes)
            CollectIds(node, done, ids);
        TodoSync(goal.Id, ids.Distinct().ToList(), done);
    }

    private static void CollectIds(GoalStore.Node node, bool deep, List<string> ids)
    {
        ids.Add(node.Id);
        if (deep)
        {
            foreach (var child in node.Children)
                CollectIds(child, true, ids);
        }
    }

    private void Remove(GoalStore.Node? node)
    {
        if (node == null || current == null)
            return;
        if (node == current.Root && IsGraph)
        {
            OpenGraphSettings(true);
            return;
        }
        if (node == current.Root)
        {
            var choice = Notice.Ask(Owner, "「" + node.Title + "」 목표를 통째로 지울게.\n쪼갠 칸이랑 " + PartnerWith() + " 나눈 말도 같이 사라져.", "지우기", "취소");
            if (choice != 0)
                return;
            RemoveCurrentGoal();
            return;
        }
        if (IsGraph)
        {
            RemoveGraphNode(node);
            return;
        }
        var parent = current.ParentOf(node);
        if (parent == null)
            return;
        var question = node.Children.Count == 0
            ? "「" + node.Title + "」 칸을 지울까?"
            : "「" + node.Title + "」 밑에 칸이 " + Count(node) + "개 있어. 같이 지울까?";
        if (Notice.Ask(Owner, question, "지우기", "취소") != 0)
            return;
        var index = parent.Children.IndexOf(node);
        parent.Children.Remove(node);
        Save();
        RenderTree(index > 0 ? parent.Children[index - 1].Id : parent.Id);
    }

    private void RemoveCurrentGoal()
    {
        book.Goals.Remove(current!);
        if (book.Goals.Count == 0)
            StartNew();
        else
            Open(book.Goals[0]);
    }

    private void OpenGraphSettings(bool askDelete)
    {
        if (!IsGraph)
            return;
        var goal = current!;
        var delete = GraphSettingsDialog.Show(Owner, goal.Root.Title, goal.Directed, SetDirected, askDelete);
        if (delete && goal == current)
        {
            RemoveCurrentGoal();
            ShowStatus("「" + goal.Root.Title + "」 관계도를 지웠어", false);
        }
        if (expanded)
            Dispatcher.BeginInvoke(() => View.Focus());
    }

    private void AddChild(GoalStore.Node? parent)
    {
        if (parent == null || current == null)
            return;
        if (parent.Leaf)
        {
            ShowStatus("말단 칸엔 칸을 못 붙여. 말단을 먼저 풀어줘", false);
            return;
        }
        var title = GoalTitleDialog.Show(Owner, "➕ 「" + parent.Title + "」 밑에 칸 붙이기", "");
        if (title != null)
            AddChildTitled(parent, title, true);
    }

    private bool AddChildTitled(GoalStore.Node? parent, string title, bool selectChild)
    {
        if (parent == null || current == null)
            return false;
        if (parent.Leaf)
        {
            ShowStatus("말단 칸엔 칸을 못 붙여. 말단을 먼저 풀어줘", false);
            return false;
        }
        if (HasChild(parent, title))
        {
            ShowStatus("「" + title + "」 칸은 벌써 있어!", false);
            return false;
        }
        var child = current.NewNode(title);
        parent.Children.Add(child);
        parent.Folded = false;
        Save();
        RenderTree(selectChild ? child.Id : parent.Id);
        return true;
    }

    // ── 관계도 ──

    private void AddGraphNode(GoalStore.Node? near)
    {
        if (!IsGraph)
            return;
        var heading = near == null ? "➕ 따로 선 칸 만들기" : "➕ 「" + near.Title + "」에 이은 칸 만들기";
        var title = GoalTitleDialog.Show(Owner, heading, "");
        if (title != null)
            AddGraphNode(near, title, true);
    }

    private GoalStore.Node? AddGraphNode(GoalStore.Node? near, string title, bool select)
    {
        if (!IsGraph)
            return null;
        var at = graph.FreeSpot(near);
        var node = current!.NewNode(title);
        node.X = at.X;
        node.Y = at.Y;
        current.Nodes.Add(node);
        if (near != null)
            current.Connect(near, node);
        Save();
        RenderTree(select || near == null ? node.Id : near.Id);
        if (!select && near == null)
            graph.Select(null);
        return node;
    }

    private void SproutGraphNode(GoalStore.Node from, Point at)
    {
        if (!IsGraph || current!.Find(from.Id) != from)
            return;
        var title = GoalTitleDialog.Show(Owner, "➕ 「" + from.Title + "」에 이은 칸 만들기", "");
        if (title == null)
            return;
        var spot = graph.FreeSpotAround(at);
        var node = current.NewNode(title);
        node.X = spot.X;
        node.Y = spot.Y;
        current.Nodes.Add(node);
        current.Connect(from, node);
        Save();
        RenderTree(node.Id);
    }

    private void Connect(GoalStore.Node from, GoalStore.Node to)
    {
        if (!IsGraph)
            return;
        var pair = "「" + from.Title + "」 · 「" + to.Title + "」";
        var link = current!.LinkOf(from, to);
        if (link == null)
        {
            current.Connect(from, to);
            Save();
            RenderTree(to.Id);
            ShowStatus("「" + from.Title + "」 " + (current.Directed ? "→" : "—") + " 「" + to.Title + "」 이었어!", false);
            return;
        }
        if (!current.Directed || link.IsBoth || (link.IsOne && link.From == from.Id))
        {
            ShowStatus(pair + " 벌써 이어져 있어", false);
            return;
        }
        if (link.IsOne)
        {
            SetDir(link, GoalStore.Link.Both, null);
            ShowStatus(pair + " 양방향이 됐어!", false);
        }
        else
        {
            SetDir(link, GoalStore.Link.One, from);
            ShowStatus("「" + from.Title + "」 → 「" + to.Title + "」 방향을 정했어!", false);
        }
    }

    private void SetDir(GoalStore.Link link, string dir, GoalStore.Node? start)
    {
        if (!IsGraph)
            return;
        if (start != null && link.From != start.Id)
        {
            link.To = link.From;
            link.From = start.Id;
        }
        link.Dir = dir;
        Save();
        graph.Refresh();
    }

    private void RemoveGraphNode(GoalStore.Node node)
    {
        var links = current!.Links.Count(l => l.Touches(node.Id));
        var question = links == 0 ? "「" + node.Title + "」 칸을 지울까?" : "「" + node.Title + "」 칸을 지울까? 연결 " + links + "개도 같이 끊겨";
        if (Notice.Ask(Owner, question, "지우기", "취소") != 0)
            return;
        current.Nodes.Remove(node);
        current.Links.RemoveAll(l => l.Touches(node.Id));
        Save();
        RenderTree(null);
    }

    private void RemoveLink(GoalStore.Link link)
    {
        if (!IsGraph || !current!.Links.Remove(link))
            return;
        Save();
        graph.Refresh();
    }

    private void FlipLink(GoalStore.Link link)
    {
        if (!IsGraph)
            return;
        if (!link.IsOne)
        {
            ShowStatus(link.IsBoth ? "양방향 연결이야" : "아직 방향을 안 정했어 — Ctrl+끌기로 정해 줘", false);
            return;
        }
        (link.From, link.To) = (link.To, link.From);
        Save();
        graph.Refresh();
    }

    private void SetDirected(bool on)
    {
        if (!IsGraph || current!.Directed == on)
            return;
        current.Directed = on;
        Save();
        graph.Refresh();
        ShowStatus(on ? "이제 연결에 방향이 있어 (화살표) — 안 정한 연결은 Ctrl+끌기로 정해 줘" : "이제 연결에 방향이 없어", false);
    }

    private void Rename(GoalStore.Node? node)
    {
        if (node == null || current == null)
            return;
        var title = GoalTitleDialog.Show(Owner, "✏ 칸 이름 고치기", node.Title);
        if (title != null && title != node.Title)
            RenameTo(node, title);
    }

    /// <summary>칸 이름을 바꾼다. 같은 층에 같은 이름이 있으면 안 바꾸고 false</summary>
    private bool RenameTo(GoalStore.Node node, string title)
    {
        var parent = current!.ParentOf(node);
        if (parent != null && !string.Equals(title, node.Title, StringComparison.OrdinalIgnoreCase) && HasChild(parent, title))
        {
            ShowStatus("「" + title + "」 칸은 벌써 있어!", false);
            return false;
        }
        node.Title = title;
        Save();
        if (node == current.Root)
            SyncPicker();
        RefreshView();
        return true;
    }

    /// <summary>칸 메모 창. 닫히면 적힌 대로 저장하고, 비워 두고 닫으면 메모를 지운다</summary>
    private void OpenNote(GoalStore.Node? node)
    {
        if (node == null || current == null)
            return;
        var goal = current;
        Func<string>? generate = !goal.UsesLlm ? null : () =>
        {
            if (!llm.IsReady)
                throw new LlmException(llm.UnavailableReason);
            var message = "[지금 트리]\n" + Outline(goal.Root, 0) + "\n[메모 칸] [" + node.Id + "] " + node.Title;
            return llm.Chat(FillPartner(NoteSystem), new[] { new LlmMessage(true, message) }, LlmMode.Fast);
        };
        var text = GoalNoteDialog.Show(Owner, node.Title, node.Note, generate).Trim();
        if (text == (node.Note ?? "").Trim())
            return;
        node.Note = text.Length == 0 ? null : text;
        Save();
        RefreshView();
    }

    /// <summary>같이 쪼개고 메모 · 말단 설명을 해 줄 파트너 이름. 파트너가 없으면 그 작품에서 정해둔 상대</summary>
    private static string PartnerName() => Partner().DisplayName;

    private static ChatProfile Partner()
    {
        var settings = Settings.Load();
        return settings.MainPartner ?? settings.Series.Helper;
    }

    private static string FillPartner(string prompt)
    {
        var who = Partner();
        return prompt.Replace("{이름}", who.DisplayName).Replace("{작품}", who.Series.Work).Replace("{말투}", who.Manner);
    }

    private void RefreshPartner()
    {
        var name = PartnerName();
        if (IsGraph)
            input.PromptText = "칸 이름 치고 Enter = 고른 칸에 이어 붙이기 (안 골랐으면 따로)";
        else if (!UsesLlm)
            input.PromptText = "칸 이름 치고 Enter = 고른 칸 밑에 붙이기";
        else
            input.PromptText = SplitWithPartner() + " (빈칸 Enter = 고른 칸 쪼개기)";
        emptyHint.Text = llm.IsReady
            ? "이루고 싶은 걸 말해줘!\n" + name + GoalMap.SubjectParticle(name) + " 같이 쪼개 줄게 ✂\n(＋ 로 관계도도 만들 수 있어)"
            : "＋ 로 목표 쪼개기나 관계도를 만들어 봐 🌱";
    }

    private static string PartnerThinking()
    {
        var name = PartnerName();
        return name + GoalMap.SubjectParticle(name) + " 생각 중…";
    }

    private static string SplitWithPartner() => PartnerWith() + " 쪼개기";

    private static string PartnerWith()
    {
        var name = PartnerName();
        return name + (GoalMap.SubjectParticle(name) == "이" ? "이랑" : "랑");
    }

    private void ToggleLeaf(GoalStore.Node? node)
    {
        if (node == null)
            return;
        node.Leaf = !node.Leaf;
        Save();
        map.Refresh();
    }

    private static bool CanLeaf(GoalStore.Node node) => node.Leaf || node.Children.Count == 0;

    private static List<GoalStore.Node> LeafChildren(GoalStore.Node node) => node.Children.Where(CanLeaf).ToList();

    private static bool IsLeafParent(GoalStore.Node node)
    {
        var kids = LeafChildren(node);
        return kids.Count > 0 && kids.All(c => c.Leaf);
    }

    private void ToggleLeafParent(GoalStore.Node? node)
    {
        if (node == null)
            return;
        var kids = LeafChildren(node);
        if (kids.Count == 0)
            return;
        var on = !IsLeafParent(node);
        foreach (var child in kids)
            child.Leaf = on;
        node.Folded = false;
        Save();
        map.Refresh();
        var skipped = node.Children.Count - kids.Count;
        if (on && skipped > 0)
            ShowStatus("밑에 칸이 있는 " + skipped + "개는 말단으로 못 정해서 뺐어", false);
    }

    private void LeafKey(GoalStore.Node? node)
    {
        if (node == null)
            return;
        if (CanLeaf(node))
            ToggleLeaf(node);
        else if (LeafChildren(node).Count > 0)
            ToggleLeafParent(node);
        else
            ShowStatus("자식 칸들 밑에 칸이 또 있어서 말단으로 못 정해", false);
    }

    // ── 칸 옮기기 ──

    private void StartMove(GoalStore.Node? node)
    {
        if (node == null || current == null)
            return;
        var parent = current.ParentOf(node);
        if (parent == null)
        {
            ShowStatus("맨 위 칸은 못 옮겨", false);
            return;
        }
        moving = node;
        moveHint.Text = "「" + node.Title + "」 옮길 부모 칸을 골라줘";
        moveBar.Visibility = Visibility.Visible;
        map.SetMoving(node);
        map.Select(parent);
        map.Focus();
        ShowStatus("↑↓←→ · 클릭으로 새 부모 칸 고르기 · Enter 확인 · Esc 취소", false);
    }

    private void ConfirmMove()
    {
        if (moving == null || current == null)
            return;
        var node = moving;
        var target = Selected;
        var parent = current.ParentOf(node);
        if (parent == null)
        {
            EndMove();
            RenderTree(null);
            ShowStatus("옮기던 칸이 없어졌어…", true);
            return;
        }
        if (target == null)
            return;
        if (target == node || Contains(node, target))
        {
            ShowStatus("자기 자신이나 자기 밑의 칸으로는 못 옮겨", true);
            return;
        }
        if (string.Equals(target.Title, node.Title, StringComparison.OrdinalIgnoreCase))
        {
            var asChild = target != parent;
            var choice = asChild
                ? Notice.Ask(Owner, "「" + target.Title + "」 칸이랑 이름이 같아. 어떡할까?", "취소", "합치기", "자식으로 정하기")
                : Notice.Ask(Owner, "「" + target.Title + "」 칸이랑 이름이 같아. 합칠까?", "취소", "합치기");
            if (choice == 1)
            {
                MergeMove(node, parent, target);
                return;
            }
            if (choice != 2)
                return;
        }
        else if (target == parent)
        {
            ShowStatus("벌써 「" + target.Title + "」 밑에 있어. 다른 칸을 골라줘", false);
            return;
        }
        if (target.Leaf)
        {
            ShowStatus("말단 칸 밑으로는 못 옮겨. 말단을 먼저 풀어줘", true);
            return;
        }
        if (ChildNamed(target, node.Title) is { } twin)
        {
            var choice = Notice.Ask(Owner, "「" + target.Title + "」 밑에 「" + twin.Title + "」 칸이 벌써 있어. 어떡할까?", "취소", "자식 칸이랑 합치기");
            if (choice == 1)
                MergeMove(node, parent, twin);
            return;
        }
        parent.Children.Remove(node);
        target.Children.Add(node);
        target.Folded = false;
        EndMove();
        Save();
        RenderTree(node.Id);
        ShowStatus("「" + node.Title + "」 칸을 「" + target.Title + "」 밑으로 옮겼어!", false);
    }

    private void MergeMove(GoalStore.Node node, GoalStore.Node parent, GoalStore.Node into)
    {
        parent.Children.Remove(node);
        var relink = new Dictionary<string, string>();
        Merge(into, node, relink);
        into.Folded = false;
        EndMove();
        Save();
        RenderTree(into.Id);
        try
        {
            if (todoStore.RelinkGoal(current!.Id, relink) > 0)
                onTodo();
        }
        catch (Exception e) when (e is System.IO.IOException or JsonException)
        {
            ShowStatus("합쳤는데 할 일을 못 이었어: " + e.Message, true);
            return;
        }
        ShowStatus("「" + node.Title + "」 칸을 「" + into.Title + "」 칸에 합쳤어!", false);
    }

    private static void Merge(GoalStore.Node into, GoalStore.Node from, Dictionary<string, string> relink)
    {
        relink[from.Id] = into.Id;
        into.Done = into.Done && from.Done;
        into.Todo = into.Todo || from.Todo;
        if (!string.IsNullOrWhiteSpace(from.Note))
            into.Note = string.IsNullOrWhiteSpace(into.Note) ? from.Note : into.Note.Trim() + "\n\n" + from.Note.Trim();
        foreach (var child in from.Children)
        {
            if (ChildNamed(into, child.Title) is { } twin)
                Merge(twin, child, relink);
            else
                into.Children.Add(child);
        }
        into.Leaf = into.Children.Count == 0 && (into.Leaf || from.Leaf);
    }

    private void CancelMove()
    {
        if (moving == null)
            return;
        var node = moving;
        EndMove();
        RenderTree(node.Id);
        ShowDefaultStatus();
    }

    private void EndMove()
    {
        moving = null;
        moveBar.Visibility = Visibility.Collapsed;
        map.SetMoving(null);
    }

    private static bool Contains(GoalStore.Node at, GoalStore.Node node) => at.Children.Any(c => c == node || Contains(c, node));

    /// <summary>말단 칸을 파트너한테 묻는다. 설명을 말 칸 · 칸 메모에 쌓고 할 일 "목표" 카테고리에 넣는다</summary>
    private async void AskLeaf(GoalStore.Node? node)
    {
        if (node == null || current == null)
            return;
        if (asking)
        {
            ShowStatus("아직 앞의 말을 생각 중이야… 답 오면 다시 물어봐줘", false);
            return;
        }
        if (!llm.IsReady)
        {
            ShowStatus(llm.UnavailableReason, true);
            return;
        }
        var goal = current;
        var partner = PartnerName();
        var system = FillPartner(LeafSystem);
        AddLine(goal, true, "「" + node.Title + "」 설명해줘");
        Save();
        var message = "[지금 트리]\n" + Outline(goal.Root, 0) + "\n[물어본 칸] [" + node.Id + "] " + node.Title;
        SetLocked(true);
        ShowStatus(partner + "한테 묻는 중…", false);
        string reply;
        try
        {
            reply = (await Task.Run(() => llm.Chat(system, new[] { new LlmMessage(true, message) }, LlmMode.Fast)))?.Trim() ?? "";
        }
        catch (Exception ex)
        {
            SetLocked(false);
            ShowStatus("실패했어 ㅠㅠ " + ex.Message, true);
            return;
        }
        SetLocked(false);
        if (reply.Length == 0)
            reply = "음… 지금은 설명이 잘 안 떠올라. 그래도 할 일에 넣어둘게!";
        AddLine(goal, false, reply);
        NoteOn(node, reply);
        Save();
        ShowDefaultStatus();
        try
        {
            var added = todoStore.AddGoal(TodoStore.GoalCategory, TodoStore.GoalCategoryTitle, goal.Id, new List<TodoStore.GoalItem> { new(node.Id, node.Title) });
            node.Todo = true;
            Save();
            if (goal == current)
                map.Refresh();
            onTodo();
            ShowStatus(added > 0 ? "할 일 목표에 넣었어!" : "이미 오늘 할 일에 있어!", false);
        }
        catch (Exception ex) when (ex is System.IO.IOException or JsonException)
        {
            ShowStatus("할 일에 못 넣었어: " + ex.Message, true);
        }
    }

    /// <summary>할 일의 "목표로 이동하기" — 그 목표를 열고 칸을 고른다. 접힌 가지 안이면 편다</summary>
    public void Reveal(string goalId, string nodeId)
    {
        var goal = book.Goals.LastOrDefault(g => g.Id == goalId);
        if (goal == null)
        {
            ShowStatus("그 목표는 지워졌나 봐…", true);
            return;
        }
        var node = goal.Find(nodeId);
        for (var at = node == null ? null : goal.ParentOf(node); at != null; at = goal.ParentOf(at))
            at.Folded = false;
        Open(goal);
        if (node == null)
        {
            ShowStatus("그 칸은 지워졌나 봐… 목표만 열어둘게", true);
            return;
        }
        RenderTree(node.Id);
    }

    private static int Count(GoalStore.Node node) => node.Children.Sum(c => 1 + Count(c));

    private static List<GoalStore.Node> SetDone(GoalStore.Node node, bool done)
    {
        var changed = new List<GoalStore.Node>();
        if (node.Done != done)
        {
            node.Done = done;
            changed.Add(node);
        }
        if (done)
        {
            foreach (var child in node.Children)
                changed.AddRange(SetDone(child, true));
        }
        return changed;
    }

    private void AddTodos(GoalStore.Goal? goal, List<GoalStore.Node> nodes)
    {
        if (goal == null || nodes.Count == 0)
            return;
        var items = nodes.Select(n => new TodoStore.GoalItem(n.Id, n.Title)).ToList();
        try
        {
            var added = todoStore.AddGoal("goal-" + goal.Id, goal.Root.Title, goal.Id, items);
            foreach (var node in nodes)
                node.Todo = true;
            Save();
            if (goal == current)
                map.Refresh();
            onTodo();
            ShowStatus(added == 0 ? "이미 오늘 할 일에 있어!" : "오늘 할 일에 " + added + "개 넣었어!", false);
        }
        catch (Exception e) when (e is System.IO.IOException or JsonException)
        {
            ShowStatus("할 일에 못 넣었어: " + e.Message, true);
        }
    }

    private void ToggleTodo(GoalStore.Node? node)
    {
        if (node == null || current == null)
            return;
        if (node.Todo)
            RemoveTodo(current, node);
        else
            AddTodos(current, new List<GoalStore.Node> { node });
    }

    private void RemoveTodo(GoalStore.Goal goal, GoalStore.Node node)
    {
        try
        {
            todoStore.RemoveGoal(goal.Id, new List<string> { node.Id });
            node.Todo = false;
            Save();
            if (goal == current)
                map.Refresh();
            onTodo();
            ShowStatus("할 일에서 뺐어!", false);
        }
        catch (Exception e) when (e is System.IO.IOException or JsonException)
        {
            ShowStatus("할 일에서 못 뺐어: " + e.Message, true);
        }
    }

    /// <summary>할 일에서 목표 맵에서 내려온 걸 손으로 지웠을 때 — 그 칸도 할 일에서 빠진 걸로</summary>
    public void DropTodo(string goalId, string nodeId)
    {
        var goal = book.Goals.FirstOrDefault(g => g.Id == goalId);
        if (goal?.Find(nodeId) is not { Todo: true } node)
            return;
        node.Todo = false;
        Save();
        if (goal == current)
            map.Refresh();
    }

    // ── 상대한테 묻기 ──

    private void Send(string text) => Send(text, text);

    /// <summary>shown 은 말 칸에 적히는 내 말, text 는 상대한테 실제로 가는 말</summary>
    private async void Send(string shown, string text)
    {
        if (asking)
        {
            ShowStatus(PartnerName() + GoalMap.SubjectParticle(PartnerName()) + " 아직 앞의 말을 생각 중이야… 답 오면 다시 보내줘", false);
            return;
        }
        if (!llm.IsReady)
        {
            ShowStatus(llm.UnavailableReason, true);
            return;
        }
        if (current == null)
        {
            var created = GoalStore.NewGoal(text.Length > TitleMax ? text[..TitleMax] + "…" : text);
            book.Goals.Insert(0, created);
            Open(created);
        }
        var goal = current!;
        var focus = Selected;
        input.Clear();
        AddLine(goal, true, shown);
        Save();
        var message = "[지금 트리]\n" + Outline(goal.Root, 0)
            + "\n[고른 칸] " + (focus == null ? "없음" : "[" + focus.Id + "] " + focus.Title)
            + "\n\n[사용자] " + text;
        var system = FillPartner(SystemPrompt);
        SetLocked(true);
        ShowStatus(PartnerThinking(), false);
        string raw;
        try
        {
            raw = await Task.Run(() => llm.Chat(system, new[] { new LlmMessage(true, message) }, LlmMode.Fast));
        }
        catch (Exception ex)
        {
            SetLocked(false);
            ShowStatus("실패했어 ㅠㅠ " + ex.Message, true);
            return;
        }
        SetLocked(false);
        Apply(goal, raw, focus?.Id);
    }

    /// <summary>상대한테 보여줄 트리 — 한 줄에 칸 하나, 들여쓰기가 깊이</summary>
    public static string Outline(GoalStore.Node node, int depth)
    {
        var output = new System.Text.StringBuilder();
        output.Append(new string(' ', depth * 2)).Append("- [").Append(node.Id).Append("] ").Append(node.Title);
        if (node.Done)
            output.Append(" ✓");
        if (node.Todo)
            output.Append(" 📌");
        if (node.Leaf)
            output.Append(" 🎯");
        output.Append('\n');
        foreach (var child in node.Children)
            output.Append(Outline(child, depth + 1));
        return output.ToString();
    }

    /// <summary>받은 답을 먹인다 — ops 대로 트리를 고치고 reply 를 말풍선으로. JSON 이 아니면 트리는 그대로</summary>
    private void Apply(GoalStore.Goal goal, string? raw, string? selectId)
    {
        var json = Parse(raw);
        if (json == null)
        {
            AddLine(goal, false, raw == null ? "…" : raw.Trim());
            Save();
            ShowDefaultStatus();
            return;
        }

        var added = 0;
        var reveal = selectId;
        var todos = new List<GoalStore.Node>();
        var finished = new List<GoalStore.Node>();
        var reopened = new List<GoalStore.Node>();
        var split = new List<(GoalStore.Node parent, List<string> titles)>();
        if (json["ops"] is JsonArray ops)
        {
            foreach (var op in ops)
            {
                var node = goal.Find(Text(op?["id"]));
                switch (Text(op?["op"]) ?? "")
                {
                    case "add":
                    {
                        var parent = goal.Find(Text(op?["parent"])) ?? goal.Root;
                        if (op?["items"] is JsonArray items)
                        {
                            foreach (var item in items)
                            {
                                var title = (Text(item) ?? "").Trim();
                                if (title.Length == 0 || HasChild(parent, title))
                                    continue;
                                parent.Children.Add(goal.NewNode(title));
                                var entry = split.FindIndex(s => s.parent == parent);
                                if (entry < 0)
                                    split.Add((parent, new List<string> { title }));
                                else
                                    split[entry].titles.Add(title);
                                added++;
                            }
                        }
                        parent.Folded = false;
                        reveal ??= parent.Id;
                        break;
                    }
                    case "rename":
                    {
                        var title = (Text(op?["title"]) ?? "").Trim();
                        if (node != null && title.Length > 0)
                            node.Title = title;
                        break;
                    }
                    case "remove":
                    {
                        var parent = node == null ? null : goal.ParentOf(node);
                        if (parent != null)
                        {
                            parent.Children.Remove(node!);
                            if (node!.Id == reveal)
                                reveal = parent.Id;
                        }
                        break;
                    }
                    case "done":
                        if (node != null)
                        {
                            var done = op?["done"] is JsonValue dv && dv.TryGetValue(out bool b) ? b : true;
                            foreach (var changed in SetDone(node, done))
                            {
                                (done ? finished : reopened).Add(changed);
                                (done ? reopened : finished).Remove(changed);
                            }
                        }
                        break;
                    case "todo":
                        if (op?["ids"] is JsonArray ids)
                        {
                            foreach (var id in ids)
                            {
                                if (goal.Find(Text(id)) is { } target && !todos.Contains(target))
                                    todos.Add(target);
                            }
                        }
                        break;
                }
            }
        }

        var reply = (Text(json["reply"]) ?? "").Trim();
        if (reply.Length == 0)
            reply = added > 0 ? added + "개로 쪼개 봤어!" : "음… 다시 말해줄래?";
        AddLine(goal, false, reply);
        foreach (var (parent, _) in split)
            NoteOn(parent, reply);
        Save();
        NotifySplit(goal, split);

        if (goal == current)
        {
            SyncPicker();
            RenderTree(reveal);
        }
        ShowDefaultStatus();
        AddTodos(goal, todos);
        SyncTodos(goal, finished.Distinct().ToList(), true);
        SyncTodos(goal, reopened.Distinct().ToList(), false);
    }

    private static string? Text(JsonNode? node) => node switch
    {
        JsonValue v when v.TryGetValue(out string? s) => s,
        JsonValue v => v.ToString(),
        _ => null,
    };

    private void NotifySplit(GoalStore.Goal goal, List<(GoalStore.Node parent, List<string> titles)> split)
    {
        if (split.Count == 0)
            return;
        var message = string.Join("\n", split.Select(s => "「" + s.parent.Title + "」 → " + string.Join(", ", s.titles)));
        OnSplit(goal.Id, split[0].parent.Id, "✂ " + PartnerName() + " · " + goal.Root.Title, message);
    }

    /// <summary>칸 메모에 말 한 덩이를 덧붙인다 — 지우지 않고 밑에 쌓는다</summary>
    private static void NoteOn(GoalStore.Node node, string text)
    {
        if (string.IsNullOrWhiteSpace(node.Note))
            node.Note = text;
        else if (!node.Note.Contains(text))
            node.Note = node.Note + "\n\n" + text;
    }

    private static bool HasChild(GoalStore.Node parent, string title) => ChildNamed(parent, title) != null;

    private static GoalStore.Node? ChildNamed(GoalStore.Node parent, string title) =>
        parent.Children.FirstOrDefault(c => string.Equals(c.Title, title, StringComparison.OrdinalIgnoreCase));

    /// <summary>답에서 JSON 객체만 떼어 읽는다 (코드블록으로 싸 오거나 앞말을 붙여 와도)</summary>
    private static JsonObject? Parse(string? raw)
    {
        if (raw == null)
            return null;
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start)
            return null;
        try
        {
            return JsonNode.Parse(raw[start..(end + 1)]) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ── 상태 ──

    private void SetLocked(bool locked)
    {
        asking = locked;
        input.IsReadOnly = locked;
    }

    private void ShowDefaultStatus()
    {
        if (asking)
            ShowStatus(PartnerThinking(), false);
        else if (!llm.IsReady && UsesLlm)
            ShowStatus(llm.UnavailableReason, true);
        else if (current == null)
            ShowStatus("목표 " + book.Goals.Count + "개 · ＋ 새로 만들기, Alt+↑↓ 갈아타기", false);
        else if (IsGraph)
            ShowStatus("판에서 N 칸 추가 (고른 칸에 이어서 · 안 골랐으면 따로) · Esc 고르기 풀기 · Ctrl+끌기 잇기 · 끌기 옮기기 · F2 이름 · Space 끝냄 · Del 지우기", false);
        else
            ShowStatus("↑↓ 칸 고르기 · 맵에서 Space 끝냄 · T 할 일 넣기/빼기 · F 접기 · N 칸 추가 · F2 이름 · L 말단 · M 옮기기 · Del 지우기", false);
    }

    private void ShowStatus(string text, bool isError)
    {
        status.Text = text;
        Css.SetPseudo(status, "error", isError);
    }

    private void Save()
    {
        try
        {
            store.Save(book);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            ShowStatus("목표를 못 적었어: " + e.Message, true);
        }
    }

    // ── 칸 모양 ──

    /// <summary>목표 목록의 한 줄 — 맨 위 칸 이름. 갈래 머리는 못 고르는 줄로, 새로 만들기 줄은 단추 하나</summary>
    private void GoalCell(FxListCell cell, GoalStore.Goal goal, bool button, Action? onNew)
    {
        Css.Remove(cell, "goal-group", "goal-item", "goal-new-row");
        var group = IsGroup(goal);
        cell.IsEnabled = !group;
        cell.Graphic = null;
        cell.Alignment = Pos.CenterLeft;
        if (goal == NewRow)
        {
            var newButton = new FxButton("＋ 새로 만들기", "float-new") { Focusable = false, HorizontalAlignment = HorizontalAlignment.Right };
            newButton.Click += () => onNew?.Invoke();
            Css.Add(cell, "goal-new-row");
            cell.Alignment = Pos.CenterRight;
            cell.Text = "";
            cell.Graphic = new FxHBox(FxRegion.Spacer(), newButton);
            return;
        }
        if (group)
        {
            Css.Add(cell, "goal-group");
            cell.Text = "";
            cell.Graphic = new FxHBox(new FxLabel(goal == Trees ? "목표" : "관계도", "goal-group-pill"), FxRegion.Spacer());
            return;
        }
        if (!button)
            Css.Add(cell, "goal-item");
        cell.Text = goal.Root.Title;
    }

    /// <summary>JavaFX 의 단축키 글자 (KeyCodeCombination 이 보여주는 모양)</summary>
    private static string KeyName(Key key) => key switch
    {
        Key.Enter => "Enter",
        Key.Space => "Space",
        Key.Delete => "Delete",
        _ => key.ToString(),
    };

    private static FxMenuItem Item(string text, Key key, Action action) => new(text, action) { Accelerator = KeyName(key) };

    /// <summary>맵 딱지의 오른쪽 클릭 메뉴 — 맵 키가 있는 건 오른쪽에 키를 적는다 (보여주기만)</summary>
    private FxContextMenu Menu(GoalStore.Node node)
    {
        var menu = new FxContextMenu();
        if (UsesLlm && node.Leaf)
            menu.Items.Add(new FxMenuItem(PartnerName() + "한테 물어보기", () => AskLeaf(node)));
        else if (UsesLlm)
            menu.Items.Add(Item(SplitWithPartner(), Key.Enter, () => Split(node)));
        var todo = Item(node.Todo ? "할 일에서 빼기" : "오늘 할 일에 넣기", Key.T, () => ToggleTodo(node));
        var done = Item(node.Done ? "안 끝낸 걸로" : "끝냄", Key.Space, () => ToggleDone(node));
        var note = new FxMenuItem("메모 보기", () => OpenNote(node));
        menu.Items.Add(Item("이름 고치기", Key.F2, () => Rename(node)));
        if (!node.Leaf)
            menu.Items.Add(Item("자식 칸 추가", Key.N, () => AddChild(node)));
        var root = current != null && node == current.Root;
        if (!root)
            menu.Items.Add(Item("다른 칸 밑으로 옮기기", Key.M, () => StartMove(node)));
        menu.Items.AddRange(new FxMenuEntry[] { new FxSeparatorMenuItem(), note, todo, done });
        if (CanLeaf(node))
            menu.Items.Add(Item(node.Leaf ? "말단 풀기" : "말단으로 정하기", Key.L, () => ToggleLeaf(node)));
        else if (LeafChildren(node).Count > 0)
            menu.Items.Add(Item(IsLeafParent(node) ? "말단의 부모 풀기" : "말단의 부모로 정하기", Key.L, () => ToggleLeafParent(node)));
        if (node.Children.Count > 0)
        {
            var fold = Item(node.Folded ? "펼치기" : "접기", Key.F, () => map.ToggleFold(node));
            if (node.Folded)
                menu.Items.InsertRange(0, new FxMenuEntry[] { fold, new FxSeparatorMenuItem() });
            else
                menu.Items.Add(fold);
        }
        var remove = Item(root ? "목표 지우기" : "지우기", Key.Delete, () => Remove(node));
        var full = Item(expanded ? "전체화면 끄기" : "전체화면", Key.F11, () => SetExpanded(!expanded));
        menu.Items.AddRange(new FxMenuEntry[] { new FxSeparatorMenuItem(), remove, new FxSeparatorMenuItem(), full });
        return menu;
    }

    private FxContextMenu GraphMenu(GoalStore.Node node)
    {
        var menu = new FxContextMenu();
        var root = current != null && node == current.Root;
        menu.Items.AddRange(new FxMenuEntry[]
        {
            Item("이은 칸 추가", Key.N, () => AddGraphNode(node)),
            Item("이름 고치기", Key.F2, () => Rename(node)),
            new FxSeparatorMenuItem(),
            new FxMenuItem("메모 보기", () => OpenNote(node)),
            Item(node.Done ? "안 끝낸 걸로" : "끝냄", Key.Space, () => ToggleDone(node)),
        });
        if (!root)
            menu.Items.AddRange(new FxMenuEntry[] { new FxSeparatorMenuItem(), Item("지우기", Key.Delete, () => Remove(node)) });
        menu.Items.AddRange(new FxMenuEntry[] { new FxSeparatorMenuItem(), Item(expanded ? "전체화면 끄기" : "전체화면", Key.F11, () => SetExpanded(!expanded)) });
        return menu;
    }

    private FxContextMenu LinkMenu(GoalStore.Link link)
    {
        var menu = new FxContextMenu();
        var from = current?.Find(link.From);
        var to = current?.Find(link.To);
        if (current is { Directed: true } && from != null && to != null)
        {
            var group = new List<FxRadioMenuItem>();
            var forward = new FxRadioMenuItem("「" + from.Title + "」 → 「" + to.Title + "」", () => SetDir(link, GoalStore.Link.One, from)) { Selected = link.IsOne, Group = group };
            var backward = new FxRadioMenuItem("「" + to.Title + "」 → 「" + from.Title + "」", () => SetDir(link, GoalStore.Link.One, to)) { Group = group };
            var both = new FxRadioMenuItem("양방향", () => SetDir(link, GoalStore.Link.Both, null)) { Selected = link.IsBoth, Group = group };
            group.AddRange(new[] { forward, backward, both });
            menu.Items.AddRange(new FxMenuEntry[] { forward, backward, both, new FxSeparatorMenuItem() });
        }
        menu.Items.Add(new FxMenuItem("연결 끊기", () => RemoveLink(link)));
        return menu;
    }

    private FxContextMenu GraphBoardMenu()
    {
        var layered = current is { Layered: true };
        return new FxContextMenu(
            new FxMenuItem("따로 선 칸 추가", () => AddGraphNode(null)),
            new FxMenuItem(layered ? "자유 그래프로 보기" : "루트부터 보기", () => SetLayered(!layered)),
            new FxMenuItem("설정…", () => OpenGraphSettings(false)),
            new FxSeparatorMenuItem(),
            Item(expanded ? "전체화면 끄기" : "전체화면", Key.F11, () => SetExpanded(!expanded)));
    }
}
