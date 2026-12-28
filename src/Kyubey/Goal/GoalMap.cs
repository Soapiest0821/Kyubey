using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Goal;

/// <summary>
/// 목표 트리를 위에서 아래로 뻗는 마인드맵으로 그린다 (Java 판 GoalMap 그대로).
/// 칸마다 둥근 딱지, 부모 밑변 가운데에서 자식 윗변 가운데로 곧은 선. 칸마다 자기 밑 칸들이 차지할 폭(span)을 재고 부모는 그 가운데.
/// 키: ↑ 부모 · ↓ 첫 자식 · ←/→ 형제. 클릭 고르기, 고른 칸을 또 누르면 메모, 두 번 누르면 부모 + 이 칸으로 검색, 오른쪽 클릭 메뉴.
/// </summary>
internal sealed class GoalMap : FxScroll
{
    private const double HGap = 10;
    private const double VGap = 26;
    private const double Pad = 10;
    private const double ChipMax = 96;
    private static readonly TimeSpan DoubleClick = TimeSpan.FromMilliseconds(300);

    private double rim;
    private readonly Board board;
    private readonly Func<GoalStore.Node, FxContextMenu> menus;
    private readonly Action onFold;
    private readonly Action<GoalStore.Node> onOpen;
    private DispatcherTimer? pendingOpen;

    private GoalStore.Goal? goal;
    private GoalStore.Node? selected;
    private GoalStore.Node? moving;
    private FxContextMenu? shownMenu;
    private readonly Dictionary<GoalStore.Node, FxLabel> chips = new(ReferenceEqualityComparer.Instance);
    private readonly List<(GoalStore.Node parent, GoalStore.Node child, Line line)> edges = new();
    private readonly List<GoalStore.Node> chipOrder = new();

    public GoalMap(Func<GoalStore.Node, FxContextMenu> menus, Action onFold, Action<GoalStore.Node> onOpen) : base(null, "goal-map")
    {
        this.menus = menus;
        this.onFold = onFold;
        this.onOpen = onOpen;
        board = new Board(this);
        Css.Add(board, "goal-board");
        Content = board;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = true;
        FocusVisualStyle = null;
        Pannable(board);
        PreviewKeyDown += ArrowKey;
    }

    /// <summary>끝 칸 바깥 여백 — 전체화면에서 끝까지 스크롤해도 가장자리에 붙지 않게</summary>
    public void SetRim(double value)
    {
        if (rim == value)
            return;
        rim = value;
        board.InvalidateMeasure();
    }

    /// <summary>판 자체가 키 포커스를 받는 자리 — GoalPane.InMap 이 본다</summary>
    public bool Contains(DependencyObject? d) => Visuals.Within(d, this);

    /// <summary>목표를 새로 그린다. selectId 칸을 고른 채로 (없으면 맨 위 칸)</summary>
    public void Show(GoalStore.Goal? goal, string? selectId)
    {
        this.goal = goal;
        chips.Clear();
        chipOrder.Clear();
        edges.Clear();
        board.Children.Clear();
        selected = null;
        if (goal == null)
            return;
        Build(goal.Root);
        foreach (var edge in edges)
            board.Children.Add(edge.line);
        foreach (var node in chipOrder)
            board.Children.Add(chips[node]);
        var target = goal.Find(selectId);
        Select(target != null && chips.ContainsKey(target) ? target : goal.Root);
    }

    public void Refresh() => Show(goal, selected?.Id);

    public GoalStore.Node? Selected => selected;

    public void Select(GoalStore.Node? node)
    {
        if (node == null || !chips.ContainsKey(node))
            return;
        if (selected != null && chips.TryGetValue(selected, out var old))
            Css.SetPseudo(old, "selected", false);
        selected = node;
        Css.SetPseudo(chips[node], "selected", true);
        Dispatcher.BeginInvoke(() => Reveal(node), DispatcherPriority.Loaded);
    }

    /// <summary>보이는 칸들을 읽는 차례 (전위 순회)</summary>
    public List<GoalStore.Node> Order()
    {
        var output = new List<GoalStore.Node>();
        if (goal != null)
            Collect(goal.Root, output);
        return output;
    }

    private static void Collect(GoalStore.Node node, List<GoalStore.Node> output)
    {
        output.Add(node);
        if (!node.Folded)
        {
            foreach (var child in node.Children)
                Collect(child, output);
        }
    }

    public void SetMoving(GoalStore.Node? node)
    {
        moving = node;
        Refresh();
    }

    public void ToggleFold(GoalStore.Node? node)
    {
        if (node == null || node.Children.Count == 0)
            return;
        node.Folded = !node.Folded;
        onFold();
        Refresh();
    }

    // ── 짓기 ──

    private int colorIndex;

    private void Build(GoalStore.Node node)
    {
        colorIndex = 0;
        BuildNode(node);
    }

    private void BuildNode(GoalStore.Node node)
    {
        var chip = Chip(node);
        Css.Add(chip, Theme.CycleClass(colorIndex++));
        chips[node] = chip;
        chipOrder.Add(node);
        if (node.Folded)
            return;
        foreach (var child in node.Children)
        {
            var line = Css.Add(new Line { IsHitTestVisible = false, Stroke = System.Windows.Media.Brushes.Gray, StrokeThickness = 1 }, "goal-edge");
            edges.Add((node, child, line));
            var before = colorIndex;
            BuildNode(child);
            Css.Add(line, Theme.CycleClass(before));
        }
    }

    private FxLabel Chip(GoalStore.Node node)
    {
        var text = node.Title;
        if (node.Folded && node.Children.Count > 0)
            text += "  ▸" + Count(node);
        var chip = new FxLabel(text, "goal-chip");
        if (goal != null && node == goal.Root)
            Css.Add(chip, "goal-chip-root");
        if (node.Done)
            Css.Add(chip, "goal-chip-done");
        if (node.Leaf)
            Css.Add(chip, "goal-chip-leaf");
        if (node == moving)
            Css.Add(chip, "goal-chip-moving");
        chip.MaxWidth = ChipMax;
        chip.WrapText = true;
        chip.Alignment = Pos.Center;
        chip.Cursor = Cursors.Hand;
        var noted = !string.IsNullOrWhiteSpace(node.Note);
        FxTooltip.Install(chip, noted ? node.Title + "\n\n" + node.Note : node.Title);
        chip.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (moving != null)
                return;
            shownMenu?.Hide();
            shownMenu = menus(node);
            shownMenu.ShowAtMouse(chip);
        };
        chip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Focus();
            if (moving != null)
            {
                CancelPendingOpen();
                Select(node);
                return;
            }
            if (e.ClickCount >= 2)
            {
                CancelPendingOpen();
                Select(node);
                Search(node);
                return;
            }
            if (selected != node)
            {
                CancelPendingOpen();
                Select(node);
                return;
            }
            // 한 번이면 두 번째 클릭이 안 오는 걸 확인하고 메모를 연다
            pendingOpen = new DispatcherTimer { Interval = DoubleClick };
            pendingOpen.Tick += (_, _) =>
            {
                CancelPendingOpen();
                if (selected == node)
                    onOpen(node);
            };
            pendingOpen.Start();
        };
        return chip;
    }

    private void CancelPendingOpen()
    {
        pendingOpen?.Stop();
        pendingOpen = null;
    }

    /// <summary>"(부모)의 (이 칸)가 뭐야" 로 구글 검색. 맨 위 칸이면 "(이 칸)가 뭐야"</summary>
    private void Search(GoalStore.Node node)
    {
        var parent = goal?.ParentOf(node);
        var title = node.Title.Trim();
        var subject = title + SubjectParticle(title) + " 뭐야";
        var query = parent == null ? subject : parent.Title.Trim() + "의 " + subject;
        var url = "https://www.google.com/search?q=" + WebUtility.UrlEncode(query.Trim());
        Task.Run(() => Browser.Open(url));
    }

    /// <summary>끝 글자에 받침이 있으면 "이", 없으면 "가". 한글이 아니면 "가"</summary>
    public static string SubjectParticle(string word)
    {
        if (word.Length == 0)
            return "가";
        var last = word[^1];
        if (last < '가' || last > '힣')
            return "가";
        return (last - '가') % 28 == 0 ? "가" : "이";
    }

    private static int Count(GoalStore.Node node) => node.Children.Sum(c => 1 + Count(c));

    // ── 키 ──

    private void ArrowKey(object sender, KeyEventArgs e)
    {
        if (selected == null || goal == null || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) || e.Key == Key.System)
            return;
        GoalStore.Node? next = null;
        switch (e.Key)
        {
            case Key.Up:
                next = goal.ParentOf(selected);
                break;
            case Key.Down:
                if (selected.Folded)
                    ToggleFold(selected);
                next = selected.Children.FirstOrDefault();
                break;
            case Key.Left:
            case Key.Right:
                if (goal.ParentOf(selected) is { } parent)
                {
                    var at = parent.Children.IndexOf(selected) + (e.Key == Key.Left ? -1 : 1);
                    if (at >= 0 && at < parent.Children.Count)
                        next = parent.Children[at];
                }
                break;
            default:
                return;
        }
        e.Handled = true;
        Select(next);
    }

    // ── 자리 ──

    /// <summary>고른 칸이 화면 밖이면 스크롤을 끌어온다</summary>
    private void Reveal(GoalStore.Node node)
    {
        if (!chips.TryGetValue(node, out var chip) || !IsLoaded)
            return;
        UpdateLayout();
        var x = Canvas.GetLeft(chip);
        var y = Canvas.GetTop(chip);
        if (double.IsNaN(x) || double.IsNaN(y))
            return;
        if (x - Pad < HorizontalOffset)
            ScrollToHorizontalOffset(x - Pad);
        else if (x + chip.ActualWidth + Pad > HorizontalOffset + ViewportWidth)
            ScrollToHorizontalOffset(x + chip.ActualWidth + Pad - ViewportWidth);
        if (y - Pad < VerticalOffset)
            ScrollToVerticalOffset(y - Pad);
        else if (y + chip.ActualHeight + Pad > VerticalOffset + ViewportHeight)
            ScrollToVerticalOffset(y + chip.ActualHeight + Pad - ViewportHeight);
    }

    /// <summary>빈 데를 잡고 끌면 판이 움직인다 (setPannable). 칸 위에선 안 끈다</summary>
    private void Pannable(FrameworkElement surface)
    {
        Point? from = null;
        double h0 = 0, v0 = 0;
        surface.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (Visuals.Ancestor<FxLabel>(e.OriginalSource as DependencyObject) != null)
                return;
            Focus();
            from = e.GetPosition(this);
            h0 = HorizontalOffset;
            v0 = VerticalOffset;
            surface.CaptureMouse();
        };
        surface.PreviewMouseMove += (_, e) =>
        {
            if (from is not { } start || e.LeftButton != MouseButtonState.Pressed)
                return;
            var now = e.GetPosition(this);
            ScrollToHorizontalOffset(h0 - (now.X - start.X));
            ScrollToVerticalOffset(v0 - (now.Y - start.Y));
        };
        surface.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (from != null)
                surface.ReleaseMouseCapture();
            from = null;
        };
    }

    /// <summary>딱지와 선을 얹는 판. 크기 재기와 자리 잡기를 같은 셈(span · rows)으로 한다</summary>
    private sealed class Board : Canvas
    {
        private readonly GoalMap map;
        private readonly Dictionary<GoalStore.Node, double> spans = new(ReferenceEqualityComparer.Instance);
        private readonly List<double> rows = new();
        private readonly Dictionary<GoalStore.Node, Size> sizes = new(ReferenceEqualityComparer.Instance);

        public Board(GoalMap map)
        {
            this.map = map;
            Background = System.Windows.Media.Brushes.Transparent;
        }

        private Size ChipSize(GoalStore.Node node)
        {
            if (sizes.TryGetValue(node, out var s))
                return s;
            var chip = map.chips[node];
            chip.Measure(new Size(ChipMax, double.PositiveInfinity));
            var w = Math.Min(ChipMax, chip.DesiredSize.Width);
            chip.Measure(new Size(w, double.PositiveInfinity));
            s = new Size(w, chip.DesiredSize.Height);
            sizes[node] = s;
            return s;
        }

        private double MeasureNode(GoalStore.Node node, int depth)
        {
            if (rows.Count <= depth)
                rows.Add(0);
            var size = ChipSize(node);
            rows[depth] = Math.Max(rows[depth], size.Height);
            double kids = 0;
            if (!node.Folded && node.Children.Count > 0)
            {
                foreach (var child in node.Children)
                    kids += MeasureNode(child, depth + 1);
                kids += HGap * (node.Children.Count - 1);
            }
            var span = Math.Max(size.Width, kids);
            spans[node] = span;
            return span;
        }

        private double TreeWidth()
        {
            spans.Clear();
            rows.Clear();
            sizes.Clear();
            return map.goal == null ? 0 : MeasureNode(map.goal.Root, 0);
        }

        private double TreeHeight() => rows.Sum() + VGap * Math.Max(0, rows.Count - 1);

        protected override Size MeasureOverride(Size constraint)
        {
            foreach (UIElement child in InternalChildren)
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var width = TreeWidth() + (Pad + map.rim) * 2;
            var height = TreeHeight() + (Pad + map.rim) * 2;
            // 판이 화면보다 작으면 화면만큼 펴서 가운데 그린다 (fitToWidth · fitToHeight)
            return new Size(Math.Max(width, map.ViewportWidth), Math.Max(height, map.ViewportHeight));
        }

        protected override Size ArrangeOverride(Size final)
        {
            if (map.goal == null)
                return final;
            // 잰 값은 Measure 때 것을 그대로 쓴다 — 여기서 다시 재면(딱지를 또 Measure 하면) 판의 Measure 가 도로 무효가 돼서
            // 재기 · 놓기가 끝없이 돈다 (WPF 가 153번 돌다 포기할 때까지 화면이 굳는다)
            var width = spans.TryGetValue(map.goal.Root, out var measured) ? measured : TreeWidth();
            var left = Math.Max(Pad + map.rim, (final.Width - width) / 2);
            Place(map.goal.Root, left, 0, Pad + map.rim);
            foreach (var (parent, child, line) in map.edges)
            {
                var from = map.chips[parent];
                var to = map.chips[child];
                var fs = ChipSize(parent);
                var ts = ChipSize(child);
                line.X1 = GetLeft(from) + fs.Width / 2;
                line.Y1 = GetTop(from) + fs.Height;
                line.X2 = GetLeft(to) + ts.Width / 2;
                line.Y2 = GetTop(to);
                line.Arrange(new Rect(0, 0, final.Width, final.Height));
            }
            foreach (var (node, chip) in map.chips)
            {
                var s = ChipSize(node);
                chip.Arrange(new Rect(GetLeft(chip), GetTop(chip), s.Width, s.Height));
            }
            return final;
        }

        private void Place(GoalStore.Node node, double left, int depth, double top)
        {
            var span = spans[node];
            var rowH = rows[depth];
            var chip = map.chips[node];
            var size = ChipSize(node);
            SetLeft(chip, Math.Round(left + (span - size.Width) / 2));
            SetTop(chip, Math.Round(top + (rowH - size.Height) / 2));
            if (node.Folded || node.Children.Count == 0)
                return;
            var kids = HGap * (node.Children.Count - 1) + node.Children.Sum(c => spans[c]);
            var x = left + (span - kids) / 2;
            var nextTop = top + rowH + VGap;
            foreach (var child in node.Children)
            {
                Place(child, x, depth + 1, nextTop);
                x += spans[child] + HGap;
            }
        }
    }
}
