using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Goal;

/// <summary>칸 이름 한 줄 받는 작은 창 (Java 판 GoalTitleDialog). Enter 면 적힌 대로, Esc · 취소면 null</summary>
internal static class GoalTitleDialog
{
    public static string? Show(Window? owner, string heading, string? initial)
    {
        var dialog = new FxStage();
        var title = new FxLabel(heading, "notice-title") { WrapText = true };
        var field = new FxTextField(initial ?? "", "dialog-textfield") { PromptText = "짧게 — 한 단어, 길어야 10자 남짓" };

        string? result = null;
        var ok = new FxButton("확인", "dialog-button-primary") { Focusable = false, IsDefault = true };
        void Sync() => ok.IsEnabled = !string.IsNullOrWhiteSpace(field.Text);
        field.TextChanged += (_, _) => Sync();
        Sync();
        ok.Click += () =>
        {
            result = field.Text.Trim();
            dialog.Close();
        };
        var cancel = new FxButton("취소", "dialog-button") { Focusable = false };
        cancel.Click += dialog.Close;

        var buttons = new FxHBox(8, cancel, ok) { Alignment = Pos.CenterRight };
        var root = Css.Add(new FxVBox(12, title, field, buttons), "dialog-root");
        root.Padding = new Thickness(22);
        root.Width = 320;

        dialog.Root = root;
        dialog.ContentRendered += (_, _) => dialog.Dispatcher.BeginInvoke(() =>
        {
            field.Focus();
            field.SelectAll();
        });
        dialog.ShowAndWait(owner);
        return result;
    }
}

/// <summary>
/// ＋ 로 새로 만들 때 뜨는 창 (Java 판 GoalKindDialog) — 이름과 어떤 식으로 정리할지 고른다.
/// 목표 쪼개기(트리, 파트너랑 같이 쪼갤지) / 관계도(연결에 방향이 있을지). Enter 면 만들고, Esc · 취소면 null
/// </summary>
internal static class GoalKindDialog
{
    public sealed record Choice(string Title, string Kind, bool Llm, bool Directed);

    public static Choice? Show(Window? owner, string? initial, bool llmReady, string llmLabel)
    {
        var dialog = new FxStage();
        var title = new FxLabel("🌱 새로 정리하기", "notice-title");
        var field = new FxTextField(initial ?? "", "dialog-textfield") { PromptText = "이름 — 목표나 중심 생각" };

        var group = new FxToggleGroup();
        var tree = Kind(group, "✂ 목표 쪼개기", GoalStore.Tree);
        var graph = Kind(group, "🕸 관계도", GoalStore.Graph);
        tree.IsSelected = true;
        var kinds = new FxHBox(6, tree, graph);

        var hint = new FxLabel("", "dialog-path-label") { WrapText = true };
        var llm = new FxCheckBox(llmLabel + " (LLM 쓰기)", "dialog-path-label") { IsSelected = llmReady, IsEnabled = llmReady };
        var directed = new FxCheckBox("방향 있는 연결 (화살표)", "dialog-path-label");

        void Sync()
        {
            var isGraph = graph.IsSelected;
            llm.Visibility = isGraph ? Visibility.Collapsed : Visibility.Visible;
            directed.Visibility = isGraph ? Visibility.Visible : Visibility.Collapsed;
            hint.Text = isGraph
                ? "중심 칸에서 시작해 아무 칸끼리나 잇는 그림이야. 고른 칸에서 N 은 이어진 칸, 아무것도 안 고르고 N 은 따로 선 칸. Ctrl+끌기를 다른 칸에 놓으면 잇기, 빈 데 놓으면 이은 새 칸."
                : "맨 위 칸을 작은 칸들로 아래로 쪼개 나가는 트리야." + (llmReady ? "" : " (Gemini 키가 없어서 손으로만)");
        }
        group.Changed += _ => Sync();
        Sync();

        Choice? result = null;
        var ok = new FxButton("만들기", "dialog-button-primary") { Focusable = false, IsDefault = true };
        void SyncOk() => ok.IsEnabled = !string.IsNullOrWhiteSpace(field.Text);
        field.TextChanged += (_, _) => SyncOk();
        SyncOk();
        ok.Click += () =>
        {
            var isGraph = graph.IsSelected;
            result = new Choice(field.Text.Trim(), isGraph ? GoalStore.Graph : GoalStore.Tree, !isGraph && llm.IsSelected, isGraph && directed.IsSelected);
            dialog.Close();
        };
        var cancel = new FxButton("취소", "dialog-button") { Focusable = false };
        cancel.Click += dialog.Close;

        var buttons = new FxHBox(8, cancel, ok) { Alignment = Pos.CenterRight };
        var root = Css.Add(new FxVBox(12, title, field, kinds, hint, llm, directed, buttons), "dialog-root");
        root.Padding = new Thickness(22);
        root.Width = 360;

        dialog.Root = root;
        dialog.ContentRendered += (_, _) => dialog.Dispatcher.BeginInvoke(() =>
        {
            field.Focus();
            field.SelectAll();
        });
        dialog.ShowAndWait(owner);
        return result;
    }

    private static FxToggleButton Kind(FxToggleGroup group, string label, string kind) =>
        new(label, "llm-mode") { UserData = kind, Group = group, Focusable = false, AllowDeselect = false };
}

/// <summary>
/// 관계도 설정 창 (Java 판 GraphSettingsDialog) — 무향 · 유향은 누르는 대로 바로 먹이고,
/// "관계도 지우기" 는 루트 이름을 똑같이 쳐야 켜진다. 지우기로 확인했으면 true
/// </summary>
internal static class GraphSettingsDialog
{
    public static bool Show(Window? owner, string rootTitle, bool directed, Action<bool> onDirected, bool askDelete)
    {
        var dialog = new FxStage();
        var title = new FxLabel("⚙ 「" + rootTitle + "」 관계도 설정", "notice-title") { WrapText = true };

        var dirLabel = new FxLabel("연결 방향", "dialog-label");
        var group = new FxToggleGroup();
        var undirected = new FxToggleButton("무향 (방향 없음)", "graph-mode-button") { Focusable = false, Group = group, AllowDeselect = false };
        var directedButton = new FxToggleButton("유향 (화살표)", "graph-mode-button") { Focusable = false, Group = group, AllowDeselect = false };
        (directed ? directedButton : undirected).IsSelected = true;
        group.Changed += picked =>
        {
            if (picked != null)
                onDirected(picked == directedButton);
        };
        var dirBar = Css.Add(new FxHBox(undirected, directedButton), "graph-mode");
        dirBar.HorizontalAlignment = HorizontalAlignment.Left;

        var deleted = false;
        var delete = new FxButton("🗑 관계도 지우기", "dialog-button-danger") { Focusable = false };
        var confirmHint = new FxLabel("칸이랑 연결이 다 사라져. 지우려면 루트 이름 「" + rootTitle + "」 을 똑같이 쳐줘", "dialog-label") { WrapText = true };
        var confirmField = new FxTextField("", "dialog-textfield") { PromptText = rootTitle };
        var confirm = new FxButton("지우기", "dialog-button-danger") { Focusable = false };
        void SyncConfirm() => confirm.IsEnabled = confirmField.Text.Trim() == rootTitle.Trim();
        confirmField.TextChanged += (_, _) => SyncConfirm();
        SyncConfirm();
        confirm.Click += () =>
        {
            deleted = true;
            dialog.Close();
        };
        FxBox.SetGrow(confirmField, true);
        var confirmRow = new FxHBox(8, confirmField, confirm) { Alignment = Pos.CenterLeft };
        var confirmBox = new FxVBox(8, confirmHint, confirmRow) { Visibility = Visibility.Collapsed };

        void OpenConfirm()
        {
            confirmBox.Visibility = Visibility.Visible;
            delete.IsEnabled = false;
            confirm.IsDefault = true;
            dialog.Dispatcher.BeginInvoke(() => confirmField.Focus(), DispatcherPriority.Loaded);
        }
        delete.Click += OpenConfirm;

        var close = new FxButton("닫기", "dialog-button") { Focusable = false };
        close.Click += dialog.Close;
        var buttons = new FxHBox(8, delete, FxRegion.Spacer(), close) { Alignment = Pos.CenterLeft };

        var root = Css.Add(new FxVBox(12, title, dirLabel, dirBar, new FxSeparator(), buttons, confirmBox), "dialog-root");
        root.Padding = new Thickness(22);
        root.Width = 340;

        dialog.Root = root;
        dialog.ContentRendered += (_, _) =>
        {
            if (askDelete)
                OpenConfirm();
        };
        dialog.ShowAndWait(owner);
        return deleted;
    }
}

/// <summary>
/// 맵 칸을 누르면 뜨는 칸 메모 창 (Java 판 GoalNoteDialog). 글 칸을 한 번 눌러야 고쳐 쓸 수 있다.
/// 저장 단추는 없다 — 닫히면 (Esc, Ctrl+Enter) 그때 적힌 대로. 비어 있으면 "자동 생성" 으로 상대한테 써 달라고 할 수 있다.
/// </summary>
internal static class GoalNoteDialog
{
    /// <param name="generate">자동 생성 단추가 부를 일 (뒤에서 돌린다). null 이면 단추를 안 띄운다</param>
    public static string Show(Window? owner, string title, string? note, Func<string>? generate)
    {
        var dialog = new FxStage();
        var heading = new FxLabel("📝 " + title, "notice-title") { WrapText = true };

        var area = new FxTextArea(note ?? "", "dialog-textfield", "prompt-area")
        {
            PromptText = generate == null ? "아직 메모가 없어. 눌러서 적어줘" : "아직 메모가 없어. 쪼개면 마도카가 한 말이 여기 적혀",
            IsReadOnly = true,
            PrefRowCount = 6,
            Width = 376,
        };
        area.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (!area.IsReadOnly)
                return;
            area.IsReadOnly = false;
            area.Focus();
        };

        var sub = new FxLabel("눌러서 고치기 · 비우면 지워져 · Esc 닫기 (닫으면 저장돼)", "dialog-path-label") { WrapText = true, MaxWidth = double.MaxValue };
        FxBox.SetGrow(sub, true);

        var auto = new FxButton("자동 생성", "dialog-button") { Focusable = false };
        void SyncAuto() => auto.Visibility = generate != null && area.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        area.TextChanged += (_, _) => SyncAuto();
        SyncAuto();
        auto.Click += async () =>
        {
            auto.IsEnabled = false;
            auto.Text = "생각 중…";
            try
            {
                var text = await Task.Run(generate!);
                if (!string.IsNullOrWhiteSpace(text))
                    area.Text = text.Trim();
            }
            catch (Exception ex)
            {
                sub.Text = "못 만들었어 ㅠㅠ " + ex.Message;
            }
            finally
            {
                auto.IsEnabled = true;
                auto.Text = "자동 생성";
            }
        };

        var bottom = new FxHBox(8, sub, auto) { Alignment = Pos.CenterLeft };
        var root = Css.Add(new FxVBox(12, heading, area, bottom), "dialog-root");
        root.Padding = new Thickness(22);
        root.Width = 420;

        dialog.Root = root;
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape || (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
            {
                e.Handled = true;
                dialog.Close();
            }
        };
        dialog.ContentRendered += (_, _) =>
        {
            root.Focusable = true;
            root.FocusVisualStyle = null;
            root.Focus();
        };
        dialog.ShowAndWait(owner);
        return area.Text;
    }
}

/// <summary>
/// 새로 만든 뒤 뜨는 길잡이 (Java 판 GoalGuideDialog) — 고른 방식에 맞는 작은 예시 그림과 쓰는 법 몇 줄.
/// "다음부터 안 보기" 를 켜고 닫으면 true.
/// </summary>
internal static class GoalGuideDialog
{
    private sealed record Spot(string Title, double X, double Y, bool Root);

    private sealed record Bond(int From, int To);

    public static bool Show(Window? owner, string kind, bool llm, bool directed, string partner)
    {
        var isGraph = kind == GoalStore.Graph;
        var dialog = new FxStage();
        var title = new FxLabel(isGraph ? "🕸 관계도는 이렇게 써" : "✂ 목표 쪼개기는 이렇게 써", "notice-title");
        var example = isGraph ? GraphExample(directed) : TreeExample();

        var steps = new FxVBox(4);
        foreach (var step in isGraph ? GraphSteps(directed) : TreeSteps(llm, partner))
            steps.Add(new FxLabel(step, "notice-message") { WrapText = true, MaxWidth = 340 });

        var off = new FxCheckBox("다음부터 안 보기", "dialog-path-label") { Focusable = false };
        var ok = new FxButton("알겠어!", "dialog-button-primary") { IsDefault = true };
        ok.Click += dialog.Close;
        var bottom = new FxHBox(8, off, FxRegion.Spacer(), ok) { Alignment = Pos.CenterLeft };

        var root = Css.Add(new FxVBox(12, title, example, steps, bottom), "dialog-root", "notice-root");
        root.Padding = new Thickness(22);
        root.Width = 384;

        dialog.Root = root;
        dialog.ContentRendered += (_, _) => ok.Focus();
        dialog.ShowAndWait(owner);
        return off.IsSelected;
    }

    private static Example TreeExample() => new(new List<Spot>
    {
        new("블로그 열기", 0, -62, true), new("글감", -110, 0, false), new("꾸미기", 0, 0, false), new("올리기", 110, 0, false),
        new("주제 10개", -130, 58, false), new("주 1편", -55, 58, false), new("도메인", 110, 58, false),
    }, new List<Bond> { new(0, 1), new(0, 2), new(0, 3), new(1, 4), new(1, 5), new(3, 6) }, false);

    private static Example GraphExample(bool directed) => new(new List<Spot>
    {
        new("이사", 0, 0, true), new("예산", -120, -48, false), new("집 크기", -120, 48, false),
        new("동네", 120, -48, false), new("출퇴근", 120, 48, false), new("대출", -40, -72, false),
    }, directed
        ? new List<Bond> { new(0, 1), new(0, 3), new(0, 2), new(0, 4), new(1, 2), new(3, 4), new(5, 1) }
        : new List<Bond> { new(0, 1), new(0, 3), new(0, 2), new(0, 4), new(1, 2), new(3, 4), new(1, 5) }, directed);

    /// <summary>partner 는 "마도카랑" 처럼 조사까지 붙인 이름</summary>
    private static List<string> TreeSteps(bool llm, string partner) => new()
    {
        llm ? "• 맨 위 칸이 목표야. 칸을 고르고 Enter 면 " + partner + " 말하면서 작은 칸들로 쪼개."
            : "• 맨 위 칸이 목표야. 칸을 고르고 Enter · N 이면 그 밑에 칸을 손으로 붙여. 입력칸에 이름 치고 Enter 도 돼.",
        "• Space 는 끝냄 표시, F 는 접기, M 은 다른 칸 밑으로 옮기기, Delete 는 지우기.",
        llm ? "• 더 안 쪼갤 칸은 L 로 말단 — 흰 테두리가 둘리고, " + partner + " 물어서 할 일로 내릴 수 있어."
            : "• 더 안 쪼갤 칸은 L 로 말단 — 흰 테두리가 둘려서 바로 손댈 칸인 게 보여.",
        "• 칸을 한 번 더 누르면 메모, 오른쪽 클릭이면 메뉴 (키도 적혀 있어).",
    };

    private static List<string> GraphSteps(bool directed) => new()
    {
        "• 가운데 칸이 중심 생각이야. 칸을 고르고 N 이면 이은 칸, 빈 데 누르고 N 이면 따로 선 칸.",
        "• Ctrl 누른 채 칸을 끌어서 다른 칸에 놓으면 둘을 잇고, 빈 데 놓으면 거기 이은 새 칸이 생겨.",
        "• 그냥 끌면 칸 옮기기. 선을 오른쪽 클릭하면 그 연결을 끊을 수 있어.",
        directed
            ? "• 연결엔 방향이 있어 — 끈 칸에서 놓은 칸 쪽으로 화살표가 가. 반대로 한 번 더 끌면 양방향, 선 오른쪽 클릭으로도 골라."
            : "• 연결엔 방향이 없어 — 빈 데 오른쪽 클릭 \"설정\" 에서 화살표를 켤 수도 있어.",
    };

    /// <summary>예시 칸과 선을 얹는 작은 판 — 한가운데가 0, 0 이고 선은 칸 테두리에서 끊는다</summary>
    private sealed class Example : Border
    {
        private const double W = 340;
        private const double H = 180;
        private const double ArrowSize = 7;

        public Example(List<Spot> spots, List<Bond> bonds, bool directed)
        {
            Css.Add(this, "goal-map");
            Width = W;
            Height = H;
            IsHitTestVisible = false;
            var canvas = new ExampleCanvas(spots, bonds, directed);
            Child = canvas;
        }

        private sealed class ExampleCanvas : Canvas
        {
            private readonly List<Spot> spots;
            private readonly List<Bond> bonds;
            private readonly List<FxLabel> chips = new();
            private readonly List<Line> lines = new();
            private readonly List<Polygon> arrows = new();

            public ExampleCanvas(List<Spot> spots, List<Bond> bonds, bool directed)
            {
                this.spots = spots;
                this.bonds = bonds;
                foreach (var _ in bonds)
                {
                    var line = Css.Add(new Line { Stroke = Brushes.Gray, StrokeThickness = 1 }, "goal-edge");
                    lines.Add(line);
                    Children.Add(line);
                    if (directed)
                    {
                        var arrow = Css.Add(new Polygon { Fill = Brushes.Gray }, "graph-arrow");
                        arrows.Add(arrow);
                        Children.Add(arrow);
                    }
                }
                var color = 0;
                foreach (var spot in spots)
                {
                    var chip = new FxLabel(spot.Title, "goal-chip", Theme.CycleClass(color++));
                    if (spot.Root)
                        Css.Add(chip, "goal-chip-root");
                    chips.Add(chip);
                    Children.Add(chip);
                }
            }

            protected override Size MeasureOverride(Size constraint)
            {
                foreach (UIElement child in InternalChildren)
                    child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return new Size(W, H);
            }

            protected override Size ArrangeOverride(Size final)
            {
                var ox = final.Width / 2;
                var oy = final.Height / 2;
                var rects = new List<Rect>();
                for (var i = 0; i < spots.Count; i++)
                {
                    var s = chips[i].DesiredSize;
                    var r = new Rect(Math.Round(ox + spots[i].X - s.Width / 2), Math.Round(oy + spots[i].Y - s.Height / 2), s.Width, s.Height);
                    chips[i].Arrange(r);
                    rects.Add(r);
                }
                for (var i = 0; i < bonds.Count; i++)
                {
                    var from = rects[bonds[i].From];
                    var to = rects[bonds[i].To];
                    var fx = from.X + from.Width / 2;
                    var fy = from.Y + from.Height / 2;
                    var tx = to.X + to.Width / 2;
                    var ty = to.Y + to.Height / 2;
                    var len = Math.Max(1, Math.Sqrt((tx - fx) * (tx - fx) + (ty - fy) * (ty - fy)));
                    var ux = (tx - fx) / len;
                    var uy = (ty - fy) / len;
                    var start = Edge(fx, fy, ux, uy, from);
                    var end = Edge(tx, ty, -ux, -uy, to);
                    lines[i].X1 = start.X;
                    lines[i].Y1 = start.Y;
                    lines[i].X2 = end.X;
                    lines[i].Y2 = end.Y;
                    lines[i].Arrange(new Rect(final));
                    if (arrows.Count > 0)
                    {
                        var bx = end.X - ux * ArrowSize;
                        var by = end.Y - uy * ArrowSize;
                        arrows[i].Points = new PointCollection
                        {
                            end,
                            new Point(bx - uy * ArrowSize * 0.55, by + ux * ArrowSize * 0.55),
                            new Point(bx + uy * ArrowSize * 0.55, by - ux * ArrowSize * 0.55),
                        };
                        arrows[i].Arrange(new Rect(final));
                    }
                }
                return final;
            }

            private static Point Edge(double cx, double cy, double ux, double uy, Rect chip)
            {
                var hw = chip.Width / 2 + 2;
                var hh = chip.Height / 2 + 2;
                var t = Math.Min(Math.Abs(ux) < 1e-6 ? double.MaxValue : hw / Math.Abs(ux), Math.Abs(uy) < 1e-6 ? double.MaxValue : hh / Math.Abs(uy));
                return new Point(cx + ux * t, cy + uy * t);
            }
        }
    }
}
