using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Goal;

/// <summary>
/// 관계도(GRAPH)를 그린다 (Java 판 GraphMap 그대로). 칸 자리는 손으로 잡는다 — 칸마다 x · y (중심 칸이 0, 0).
/// 판의 한가운데가 늘 0, 0 이고, 판 크기는 0, 0 에서 제일 먼 칸까지를 양쪽으로 똑같이 잡는다.
/// 마우스: 클릭 고르기, 고른 칸을 또 누르면 메모, 끌기 옮기기, Ctrl+끌기 다른 칸에 놓으면 잇기 · 빈 데 놓으면 이은 새 칸,
/// 빈 데 누르기 고르기 풀기, 연결 선 클릭 그 연결 고르기, 오른쪽 클릭 메뉴. 키: ←↑→↓ 그쪽에서 가장 가까운 칸으로.
/// 루트부터 보기(layered): 중심 칸에서 연결 몇 번 만에 닿는지 같은 칸끼리 한 세로줄로 늘어놓는다 (엇갈림을 줄여서).
/// </summary>
internal sealed partial class GraphMap : FxScroll
{
    private const double Pad = 30;
    private const double ChipMax = 110;
    private const double Step = 90;
    private const double Arrow = 8;
    private const double ColGap = 70;
    private const double RowGap = 16;
    private const int Sweeps = 12;
    private const double LaneRatio = 0.6;
    private const double LaneMin = 40;
    private const int NotePeek = 80;

    private double rim;
    private readonly Board board;
    private readonly Func<GoalStore.Node, FxContextMenu> menus;
    private readonly Func<GoalStore.Link, FxContextMenu> linkMenus;
    private readonly Action onMoved;
    private readonly Action<GoalStore.Node> onOpen;
    private readonly Action<GoalStore.Node, GoalStore.Node> onConnect;
    private readonly Action<GoalStore.Node, Point> onSprout;

    private GoalStore.Goal? goal;
    private GoalStore.Node? selected;
    private GoalStore.Link? selectedLink;
    private FxContextMenu? shownMenu;
    private readonly Dictionary<GoalStore.Node, FxLabel> chips = new(ReferenceEqualityComparer.Instance);
    private readonly List<GoalStore.Node> chipOrder = new();
    private readonly List<Edge> edges = new();
    private readonly Line rubber;
    private Point? hover;
    private List<List<GoalStore.Node>>? columns;
    private bool looseColumn;
    private readonly Dictionary<GoalStore.Node, int> lanes = new(ReferenceEqualityComparer.Instance);
    private readonly List<int> laneCounts = new();
    private readonly Dictionary<GoalStore.Node, Point> placed = new(ReferenceEqualityComparer.Instance);

    private sealed record Edge(GoalStore.Link Link, GoalStore.Node From, GoalStore.Node To, Line Line, Line Hit, Polygon? Head, Polygon? Back);

    public GraphMap(Func<GoalStore.Node, FxContextMenu> menus, Func<GoalStore.Link, FxContextMenu> linkMenus,
        Action onMoved, Action<GoalStore.Node> onOpen, Action<GoalStore.Node, GoalStore.Node> onConnect,
        Action<GoalStore.Node, Point> onSprout) : base(null, "goal-map")
    {
        this.menus = menus;
        this.linkMenus = linkMenus;
        this.onMoved = onMoved;
        this.onOpen = onOpen;
        this.onConnect = onConnect;
        this.onSprout = onSprout;
        board = new Board(this);
        Css.Add(board, "goal-board");
        Content = board;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = true;
        FocusVisualStyle = null;
        // 빈 데를 누르면 고른 칸을 푼다 — 그래야 N 이 따로 선 칸을 만든다
        board.MouseLeftButtonDown += (_, e) =>
        {
            Focus();
            Select(null);
        };
        board.MouseMove += (_, e) =>
        {
            var at = e.GetPosition(board);
            hover = columns == null ? ToWorld(at.X, at.Y) : null;
        };
        rubber = Css.Add(new Line { IsHitTestVisible = false, Visibility = Visibility.Hidden, Stroke = Brushes.Gray, StrokeThickness = 1.5 }, "graph-rubber");
        PreviewKeyDown += ArrowKey;
    }

    public void SetRim(double value)
    {
        if (rim == value)
            return;
        rim = value;
        board.InvalidateMeasure();
    }

    public bool Contains(DependencyObject? d) => Visuals.Within(d, this);

    /// <summary>관계도를 새로 그린다. selectId 칸을 고른 채로 (없으면 아무것도 안 고른다)</summary>
    public void Show(GoalStore.Goal? goal, string? selectId)
    {
        if (goal != this.goal)
            hover = null;
        this.goal = goal;
        chips.Clear();
        chipOrder.Clear();
        edges.Clear();
        placed.Clear();
        columns = null;
        lanes.Clear();
        laneCounts.Clear();
        board.Children.Clear();
        selected = null;
        selectedLink = null;
        if (goal == null)
            return;
        if (goal.Layered)
        {
            columns = Layers();
            hover = null;
        }
        var color = 0;
        foreach (var node in goal.GraphNodes())
        {
            var chip = Chip(node);
            Css.Add(chip, Theme.CycleClass(color++));
            chips[node] = chip;
            chipOrder.Add(node);
        }
        foreach (var link in goal.Links)
        {
            var from = goal.Find(link.From);
            var to = goal.Find(link.To);
            if (from == null || to == null || !chips.ContainsKey(from) || !chips.ContainsKey(to))
                continue;
            edges.Add(MakeEdge(link, from, to));
        }
        foreach (var edge in edges)
        {
            board.Children.Add(edge.Line);
            if (edge.Head != null)
                board.Children.Add(edge.Head);
            if (edge.Back != null)
                board.Children.Add(edge.Back);
            board.Children.Add(edge.Hit);
        }
        foreach (var node in chipOrder)
            board.Children.Add(chips[node]);
        board.Children.Add(rubber);
        Select(goal.Find(selectId));
    }

    public void Refresh()
    {
        var link = selectedLink;
        Show(goal, selected?.Id);
        if (link != null)
            SelectLink(link);
    }

    public GoalStore.Node? Selected => selected;
    public GoalStore.Link? SelectedLink => selectedLink;

    public void SelectLink(GoalStore.Link link)
    {
        if (EdgeOf(link) is not { } edge)
            return;
        Select(null, false);
        selectedLink = link;
        MarkLink(edge, true);
    }

    private Edge? EdgeOf(GoalStore.Link? link) => link == null ? null : edges.FirstOrDefault(e => e.Link == link);

    private static void MarkLink(Edge edge, bool on)
    {
        Css.SetPseudo(edge.Line, "selected", on);
        if (edge.Head != null)
            Css.SetPseudo(edge.Head, "selected", on);
        if (edge.Back != null)
            Css.SetPseudo(edge.Back, "selected", on);
    }

    public void Select(GoalStore.Node? node) => Select(node, true);

    private void Select(GoalStore.Node? node, bool reveal)
    {
        if (node != null && !chips.ContainsKey(node))
            return;
        if (EdgeOf(selectedLink) is { } picked)
            MarkLink(picked, false);
        selectedLink = null;
        if (selected != null && chips.TryGetValue(selected, out var old))
            Css.SetPseudo(old, "selected", false);
        selected = node;
        foreach (var edge in edges)
        {
            Css.SetPseudo(chips[edge.From], "linked", false);
            Css.SetPseudo(chips[edge.To], "linked", false);
        }
        foreach (var edge in edges)
        {
            var touches = node != null && (edge.From == node || edge.To == node);
            Css.SetPseudo(edge.Line, "linked", touches);
            if (edge.From == node)
                Css.SetPseudo(chips[edge.To], "linked", true);
            else if (edge.To == node)
                Css.SetPseudo(chips[edge.From], "linked", true);
        }
        if (node != null)
        {
            Css.SetPseudo(chips[node], "selected", true);
            if (reveal)
                Dispatcher.BeginInvoke(() => Reveal(node), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>입력칸 ↑↓ 가 옮겨 다니는 차례 — 중심 칸, 그다음 만든 차례</summary>
    public List<GoalStore.Node> Order() => goal == null ? new List<GoalStore.Node>() : goal.GraphNodes();

    /// <summary>새 칸을 둘 빈자리. near 가 있으면 그 칸 둘레 (중심 칸 반대쪽부터), 없으면 마우스 자리나 화면 가운데 둘레</summary>
    public Point FreeSpot(GoalStore.Node? near)
    {
        if (near != null)
        {
            var cx = near.X ?? 0;
            var cy = near.Y ?? 0;
            var start = cx == 0 && cy == 0 ? -Math.PI / 2 : Math.Atan2(cy, cx);
            return Spiral(cx, cy, start);
        }
        if (columns != null)
            return FreeSpotAround(new Point(0, 0));
        return FreeSpotAround(hover ?? ViewCenter());
    }

    public Point FreeSpotAround(Point at) => IsFree(at.X, at.Y) ? at : Spiral(at.X, at.Y, 0);

    private Point Spiral(double cx, double cy, double start)
    {
        for (var ring = 1; ring < 12; ring++)
        {
            var slots = 8 * ring;
            for (var k = 0; k < slots; k++)
            {
                var side = (k + 1) / 2 * (k % 2 == 0 ? 1 : -1);
                var angle = start + side * (2 * Math.PI / slots);
                var x = cx + Math.Cos(angle) * Step * ring;
                var y = cy + Math.Sin(angle) * Step * ring * 0.7;
                if (IsFree(x, y))
                    return new Point(x, y);
            }
        }
        return new Point(cx + Step, cy);
    }

    private bool IsFree(double x, double y)
    {
        if (goal == null)
            return true;
        foreach (var node in goal.GraphNodes())
        {
            var dx = (x - (node.X ?? 0)) / (ChipMax * 0.9);
            var dy = (y - (node.Y ?? 0)) / 50;
            if (dx * dx + dy * dy < 1)
                return false;
        }
        return true;
    }

    private Point ViewCenter() =>
        ToWorld(HorizontalOffset + Math.Min(ViewportWidth, board.ActualWidth) / 2, VerticalOffset + Math.Min(ViewportHeight, board.ActualHeight) / 2);

    private Point ToWorld(double boardX, double boardY) => new(boardX - board.ActualWidth / 2, boardY - board.ActualHeight / 2);

    private double Px(GoalStore.Node node) => placed.TryGetValue(node, out var at) ? at.X : node.X ?? 0;
    private double Py(GoalStore.Node node) => placed.TryGetValue(node, out var at) ? at.Y : node.Y ?? 0;

    // ── 루트부터 ──

    private List<List<GoalStore.Node>> Layers()
    {
        var g = goal!;
        var all = g.GraphNodes();
        var near = new Dictionary<GoalStore.Node, List<GoalStore.Node>>(ReferenceEqualityComparer.Instance);
        var ahead = new Dictionary<GoalStore.Node, List<GoalStore.Node>>(ReferenceEqualityComparer.Instance);
        foreach (var node in all)
        {
            near[node] = new();
            ahead[node] = new();
        }
        foreach (var link in g.Links)
        {
            var from = g.Find(link.From);
            var to = g.Find(link.To);
            if (from == null || to == null || from == to || !near.ContainsKey(from) || !near.ContainsKey(to))
                continue;
            if (!near[from].Contains(to))
            {
                near[from].Add(to);
                near[to].Add(from);
            }
            if (!g.Directed || link.Goes(from.Id, to.Id))
                ahead[from].Add(to);
            if (!g.Directed || link.Goes(to.Id, from.Id))
                ahead[to].Add(from);
        }

        var depth = new Dictionary<GoalStore.Node, int>(ReferenceEqualityComparer.Instance);
        var cols = new List<List<GoalStore.Node>>();
        var queue = new List<GoalStore.Node> { g.Root };
        depth[g.Root] = 0;
        for (var i = 0; i < queue.Count; i++)
        {
            var node = queue[i];
            var d = depth[node];
            if (cols.Count <= d)
                cols.Add(new());
            cols[d].Add(node);
            foreach (var next in ahead[node])
            {
                if (!depth.ContainsKey(next))
                {
                    depth[next] = d + 1;
                    queue.Add(next);
                }
            }
        }

        var best = Copy(cols);
        var bestCross = Crossings(cols, near);
        for (var sweep = 0; sweep < Sweeps && bestCross > 0; sweep++)
        {
            if (sweep % 2 == 0)
            {
                for (var c = 1; c < cols.Count; c++)
                    SortBy(cols[c], cols[c - 1], near);
            }
            else
            {
                for (var c = cols.Count - 2; c >= 0; c--)
                    SortBy(cols[c], cols[c + 1], near);
            }
            var cross = Crossings(cols, near);
            if (cross < bestCross)
            {
                bestCross = cross;
                best = Copy(cols);
            }
        }

        var loose = all.Where(n => !depth.ContainsKey(n)).ToList();
        looseColumn = loose.Count > 0;
        if (looseColumn)
            best.Add(loose);
        foreach (var col in best)
            laneCounts.Add(AssignLanes(col, near));
        return best;
    }

    private int AssignLanes(List<GoalStore.Node> col, Dictionary<GoalStore.Node, List<GoalStore.Node>> near)
    {
        var count = col.Count > 1 ? 2 : 1;
        var prev = -1;
        foreach (var node in col)
        {
            var used = near[node].Where(o => col.Contains(o) && lanes.ContainsKey(o)).Select(o => lanes[o]).ToList();
            var lane = -1;
            for (var k = 0; k < count && lane < 0; k++)
            {
                if (k != prev && !used.Contains(k))
                    lane = k;
            }
            if (lane < 0)
            {
                lane = 0;
                while (used.Contains(lane))
                    lane++;
            }
            lanes[node] = lane;
            count = Math.Max(count, lane + 1);
            prev = lane;
        }
        return count;
    }

    private static void SortBy(List<GoalStore.Node> col, List<GoalStore.Node> reference, Dictionary<GoalStore.Node, List<GoalStore.Node>> near)
    {
        var key = new Dictionary<GoalStore.Node, double>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < col.Count; i++)
        {
            var node = col[i];
            double sum = 0;
            var count = 0;
            foreach (var other in near[node])
            {
                var at = reference.IndexOf(other);
                if (at >= 0)
                {
                    sum += at;
                    count++;
                }
            }
            key[node] = count > 0 ? sum / count / Math.Max(1, reference.Count - 1) : (double)i / Math.Max(1, col.Count - 1);
        }
        // Java 의 List.sort 는 안정 정렬 — OrderBy 도 그렇다
        var sorted = col.OrderBy(n => key[n]).ToList();
        col.Clear();
        col.AddRange(sorted);
    }

    private static int Crossings(List<List<GoalStore.Node>> cols, Dictionary<GoalStore.Node, List<GoalStore.Node>> near)
    {
        var total = 0;
        for (var c = 0; c + 1 < cols.Count; c++)
        {
            var left = cols[c];
            var right = cols[c + 1];
            var pairs = new List<(int, int)>();
            for (var i = 0; i < left.Count; i++)
            {
                foreach (var other in near[left[i]])
                {
                    var j = right.IndexOf(other);
                    if (j >= 0)
                        pairs.Add((i, j));
                }
            }
            for (var a = 0; a < pairs.Count; a++)
            {
                for (var b = a + 1; b < pairs.Count; b++)
                {
                    if ((long)(pairs[a].Item1 - pairs[b].Item1) * (pairs[a].Item2 - pairs[b].Item2) < 0)
                        total++;
                }
            }
        }
        return total;
    }

    private static List<List<GoalStore.Node>> Copy(List<List<GoalStore.Node>> cols) => cols.Select(c => c.ToList()).ToList();

    // ── 짓기 ──

    private FxLabel Chip(GoalStore.Node node)
    {
        var chip = new FxLabel(node.Title, "goal-chip");
        if (node == goal!.Root)
            Css.Add(chip, "goal-chip-root");
        if (node.Done)
            Css.Add(chip, "goal-chip-done");
        chip.MaxWidth = ChipMax;
        chip.WrapText = true;
        chip.Alignment = Pos.Center;
        chip.Cursor = Cursors.Hand;
        FxTooltip.Install(chip, () => About(node));
        chip.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowMenu(menus(node), chip);
        };

        Point press = default;
        double startX = 0, startY = 0;
        var linking = false;
        var wasSelected = false;
        var moved = false;
        GoalStore.Node? aimed = null;
        chip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Focus();
            press = e.GetPosition(board);
            startX = node.X ?? 0;
            startY = node.Y ?? 0;
            linking = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            wasSelected = selected == node;
            moved = false;
            Select(node, false);
            chip.CaptureMouse();
            if (linking)
            {
                var cx = Canvas.GetLeft(chip) + chip.ActualWidth / 2;
                var cy = Canvas.GetTop(chip) + chip.ActualHeight / 2;
                rubber.X1 = rubber.X2 = cx;
                rubber.Y1 = rubber.Y2 = cy;
                rubber.Visibility = Visibility.Visible;
                Panel.SetZIndex(rubber, 1000);
            }
        };
        chip.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || !chip.IsMouseCaptured)
                return;
            var at = e.GetPosition(board);
            if (Math.Abs(at.X - press.X) + Math.Abs(at.Y - press.Y) > 2)
                moved = true;
            if (linking)
            {
                rubber.X2 = at.X;
                rubber.Y2 = at.Y;
                var over = ChipAt(at);
                Aim(ref aimed, over == node ? null : over);
                return;
            }
            if (columns != null)
                return;
            node.X = startX + (at.X - press.X);
            node.Y = startY + (at.Y - press.Y);
            board.InvalidateMeasure();
        };
        chip.MouseLeftButtonUp += (_, e) =>
        {
            if (!chip.IsMouseCaptured)
                return;
            chip.ReleaseMouseCapture();
            e.Handled = true;
            var at = e.GetPosition(board);
            if (linking)
            {
                linking = false;
                rubber.Visibility = Visibility.Hidden;
                Aim(ref aimed, null);
                var target = ChipAt(at);
                if (target != null && target != node)
                    onConnect(node, target);
                else if (target == null && moved)
                {
                    var spot = columns != null ? FreeSpot(node) : ToWorld(at.X, at.Y);
                    Dispatcher.BeginInvoke(() => onSprout(node, spot));
                }
                return;
            }
            if (moved)
            {
                if (columns == null)
                    onMoved();
                return;
            }
            // 안 고른 칸은 누를 때 고르기만 했고, 고른 칸을 또 누르면 메모
            if (wasSelected && selected == node && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                onOpen(node);
        };
        return chip;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>칸에 마우스를 올려두면 뜨는 글 — 이름, 연결 수 (뒤로 · 앞으로), 깊이 (안 닿으면 고립), 메모 앞부분</summary>
    private string About(GoalStore.Node node)
    {
        var g = goal!;
        var depth = new Dictionary<GoalStore.Node, int>(ReferenceEqualityComparer.Instance);
        var loose = new HashSet<GoalStore.Node>(ReferenceEqualityComparer.Instance);
        Depths(depth, loose);
        var d = depth.GetValueOrDefault(node, 0);
        var near = new List<GoalStore.Node>();
        int ends = 0, back = 0, front = 0;
        var both = false;
        foreach (var link in g.Links)
        {
            if (!link.Touches(node.Id))
                continue;
            var other = g.Find(node.Id == link.From ? link.To : link.From);
            if (other == null || other == node)
                continue;
            if (!near.Contains(other))
                near.Add(other);
            if (g.Directed)
            {
                ends += link.IsBoth ? 2 : 1;
                both |= link.IsBoth;
                if (link.Goes(node.Id, other.Id))
                    back++;
                if (link.Goes(other.Id, node.Id))
                    front++;
            }
            else
            {
                ends++;
                var o = depth.GetValueOrDefault(other, 0);
                if (o > d)
                    back++;
                else if (o < d)
                    front++;
            }
        }
        var output = new System.Text.StringBuilder(node.Title);
        if (both)
            output.Append("\n이어진 칸 ").Append(near.Count);
        output.Append("\n연결 ").Append(ends).Append(" (").Append(back == 0 ? "말단" : "뒤로 " + back)
            .Append(" · ").Append(node == g.Root ? "루트" : "앞으로 " + front).Append(')');
        output.Append("\n깊이 ").Append(d);
        if (loose.Contains(node))
            output.Append(" (고립)");
        if (!string.IsNullOrWhiteSpace(node.Note))
        {
            var note = Spaces().Replace(node.Note.Trim(), " ");
            output.Append("\n\n").Append(note.Length > NotePeek ? note[..NotePeek] + "…" : note);
        }
        return output.ToString();
    }

    private void Depths(Dictionary<GoalStore.Node, int> depth, HashSet<GoalStore.Node> loose)
    {
        var g = goal!;
        var sources = new List<GoalStore.Node> { g.Root };
        while (true)
        {
            var queue = new List<GoalStore.Node>(sources);
            foreach (var source in sources)
                depth[source] = 0;
            for (var i = 0; i < queue.Count; i++)
            {
                var at = queue[i];
                foreach (var link in g.Links)
                {
                    if (Across(link, at) is { } next && !depth.ContainsKey(next))
                    {
                        depth[next] = depth[at] + 1;
                        queue.Add(next);
                    }
                }
            }
            var left = g.GraphNodes().Where(n => !depth.ContainsKey(n)).ToList();
            if (left.Count == 0)
                return;
            foreach (var node in left)
                loose.Add(node);
            sources = left.Where(node => !left.Any(other => g.Links.Any(link => Across(link, other) == node))).ToList();
            if (sources.Count == 0)
                sources.Add(left[0]);
        }
    }

    private GoalStore.Node? Across(GoalStore.Link link, GoalStore.Node at)
    {
        if (!link.Touches(at.Id))
            return null;
        var other = goal!.Find(at.Id == link.From ? link.To : link.From);
        if (other == null || other == at)
            return null;
        return !goal.Directed || link.Goes(at.Id, other.Id) ? other : null;
    }

    private Edge MakeEdge(GoalStore.Link link, GoalStore.Node from, GoalStore.Node to)
    {
        var line = Css.Add(new Line { IsHitTestVisible = false, Stroke = Brushes.Gray, StrokeThickness = 1 }, "goal-edge");
        var hit = Css.Add(new Line { Stroke = Brushes.Transparent, StrokeThickness = 10, Cursor = Cursors.Hand }, "graph-edge-hit");
        hit.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            SelectLink(link);
            ShowMenu(linkMenus(link), hit);
        };
        hit.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Focus();
            SelectLink(link);
        };
        var pointed = goal!.Directed && (link.IsOne || link.IsBoth);
        return new Edge(link, from, to, line, hit, pointed ? NewArrow() : null, goal.Directed && link.IsBoth ? NewArrow() : null);
    }

    private static Polygon NewArrow() => Css.Add(new Polygon { IsHitTestVisible = false, Fill = Brushes.Gray }, "graph-arrow");

    private void ShowMenu(FxContextMenu? menu, FrameworkElement anchor)
    {
        shownMenu?.Hide();
        shownMenu = menu;
        menu?.ShowAtMouse(anchor);
    }

    private void Aim(ref GoalStore.Node? aimed, GoalStore.Node? to)
    {
        if (aimed == to)
            return;
        if (aimed != null && chips.TryGetValue(aimed, out var was))
            Css.SetPseudo(was, "link-target", false);
        aimed = to;
        if (to != null)
            Css.SetPseudo(chips[to], "link-target", true);
    }

    private GoalStore.Node? ChipAt(Point at)
    {
        foreach (var (node, chip) in chips)
        {
            var rect = new Rect(Canvas.GetLeft(chip), Canvas.GetTop(chip), chip.ActualWidth, chip.ActualHeight);
            if (rect.Contains(at))
                return node;
        }
        return null;
    }

    // ── 키 ──

    private void ArrowKey(object sender, KeyEventArgs e)
    {
        if (goal == null || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) || e.Key == Key.System)
            return;
        double dirX = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0;
        double dirY = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
        if (dirX == 0 && dirY == 0)
            return;
        e.Handled = true;
        if (selected == null)
        {
            Select(goal.Root);
            return;
        }
        var sx = Px(selected);
        var sy = Py(selected);
        GoalStore.Node? best = null;
        var bestScore = double.MaxValue;
        foreach (var node in goal.GraphNodes())
        {
            if (node == selected)
                continue;
            var dx = Px(node) - sx;
            var dy = Py(node) - sy;
            var along = dx * dirX + dy * dirY;
            if (along <= 1)
                continue;
            var across = Math.Abs(dx * dirY) + Math.Abs(dy * dirX);
            var score = along + across * 2;
            if (score < bestScore)
            {
                bestScore = score;
                best = node;
            }
        }
        if (best != null)
            Select(best);
    }

    // ── 자리 ──

    private void Reveal(GoalStore.Node node)
    {
        if (!chips.TryGetValue(node, out var chip) || !IsLoaded)
            return;
        UpdateLayout();
        const double margin = 10;
        var x = Canvas.GetLeft(chip);
        var y = Canvas.GetTop(chip);
        if (double.IsNaN(x) || double.IsNaN(y))
            return;
        if (x - margin < HorizontalOffset)
            ScrollToHorizontalOffset(x - margin);
        else if (x + chip.ActualWidth + margin > HorizontalOffset + ViewportWidth)
            ScrollToHorizontalOffset(x + chip.ActualWidth + margin - ViewportWidth);
        if (y - margin < VerticalOffset)
            ScrollToVerticalOffset(y - margin);
        else if (y + chip.ActualHeight + margin > VerticalOffset + ViewportHeight)
            ScrollToVerticalOffset(y + chip.ActualHeight + margin - ViewportHeight);
    }

    /// <summary>딱지와 선을 얹는 판. 한가운데가 0, 0</summary>
    private sealed class Board : Canvas
    {
        private readonly GraphMap map;

        public Board(GraphMap map)
        {
            this.map = map;
            Background = Brushes.Transparent;
        }

        /// <summary>Measure 때 잰 딱지 크기 — Arrange 에서 다시 재면 판의 Measure 가 도로 무효가 돼서 끝없이 돈다</summary>
        private readonly Dictionary<FxLabel, Size> measured = new(ReferenceEqualityComparer.Instance);

        private Size ChipSize(FxLabel chip)
        {
            if (measured.TryGetValue(chip, out var known))
                return known;
            chip.Measure(new Size(ChipMax, double.PositiveInfinity));
            var w = Math.Min(ChipMax, chip.DesiredSize.Width);
            chip.Measure(new Size(w, double.PositiveInfinity));
            var size = new Size(w, chip.DesiredSize.Height);
            measured[chip] = size;
            return size;
        }

        /// <summary>루트부터 볼 때 보이는 자리를 잡는다 (placed)</summary>
        private void ArrangeLayers()
        {
            map.placed.Clear();
            if (map.columns == null)
                return;
            var centers = new List<double>();
            var laneGaps = new List<double>();
            double x = 0;
            for (var c = 0; c < map.columns.Count; c++)
            {
                if (c > 0)
                    x += ColGap + (map.looseColumn && c == map.columns.Count - 1 ? ColGap : 0);
                double w = 0;
                foreach (var node in map.columns[c])
                    w = Math.Max(w, ChipSize(map.chips[node]).Width);
                var gap = Math.Max(LaneMin, w * LaneRatio);
                w += (map.laneCounts[c] - 1) * gap;
                laneGaps.Add(gap);
                centers.Add(x + w / 2);
                x += w;
            }
            var shift = x / 2;
            for (var c = 0; c < map.columns.Count; c++)
            {
                var col = map.columns[c];
                var total = RowGap * (col.Count - 1) + col.Sum(n => ChipSize(map.chips[n]).Height);
                var y = -total / 2;
                foreach (var node in col)
                {
                    var h = ChipSize(map.chips[node]).Height;
                    var offset = (map.lanes[node] - (map.laneCounts[c] - 1) / 2.0) * laneGaps[c];
                    map.placed[node] = new Point(centers[c] - shift + offset, y + h / 2);
                    y += h + RowGap;
                }
            }
        }

        private (double rx, double ry) Reach()
        {
            ArrangeLayers();
            double rx = 0, ry = 0;
            foreach (var (node, chip) in map.chips)
            {
                var s = ChipSize(chip);
                rx = Math.Max(rx, Math.Abs(map.Px(node)) + s.Width / 2);
                ry = Math.Max(ry, Math.Abs(map.Py(node)) + s.Height / 2);
            }
            return (rx, ry);
        }

        protected override Size MeasureOverride(Size constraint)
        {
            measured.Clear();
            foreach (UIElement child in InternalChildren)
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var (rx, ry) = Reach();
            var w = rx * 2 + (Pad + map.rim) * 2;
            var h = ry * 2 + (Pad + map.rim) * 2;
            return new Size(Math.Max(w, map.ViewportWidth), Math.Max(h, map.ViewportHeight));
        }

        protected override Size ArrangeOverride(Size final)
        {
            if (map.goal == null)
                return final;
            ArrangeLayers();
            var ox = final.Width / 2;
            var oy = final.Height / 2;
            var sizes = new Dictionary<GoalStore.Node, Size>(ReferenceEqualityComparer.Instance);
            foreach (var (node, chip) in map.chips)
            {
                var s = ChipSize(chip);
                sizes[node] = s;
                var x = Math.Round(ox + map.Px(node) - s.Width / 2);
                var y = Math.Round(oy + map.Py(node) - s.Height / 2);
                SetLeft(chip, x);
                SetTop(chip, y);
                chip.Arrange(new Rect(x, y, s.Width, s.Height));
            }
            foreach (var edge in map.edges)
                PlaceEdge(edge, sizes, final);
            map.rubber.Arrange(new Rect(0, 0, final.Width, final.Height));
            return final;
        }

        private void PlaceEdge(Edge edge, Dictionary<GoalStore.Node, Size> sizes, Size final)
        {
            var from = map.chips[edge.From];
            var to = map.chips[edge.To];
            var fs = sizes[edge.From];
            var ts = sizes[edge.To];
            var fx = GetLeft(from) + fs.Width / 2;
            var fy = GetTop(from) + fs.Height / 2;
            var tx = GetLeft(to) + ts.Width / 2;
            var ty = GetTop(to) + ts.Height / 2;
            var len = Math.Max(1, Math.Sqrt((tx - fx) * (tx - fx) + (ty - fy) * (ty - fy)));
            var ux = (tx - fx) / len;
            var uy = (ty - fy) / len;
            var start = Border(fx, fy, ux, uy, fs);
            var end = Border(tx, ty, -ux, -uy, ts);
            foreach (var line in new[] { edge.Line, edge.Hit })
            {
                line.X1 = start.X;
                line.Y1 = start.Y;
                line.X2 = end.X;
                line.Y2 = end.Y;
                line.Arrange(new Rect(0, 0, final.Width, final.Height));
            }
            if (edge.Head != null)
                Head(edge.Head, end, ux, uy, final);
            if (edge.Back != null)
                Head(edge.Back, start, -ux, -uy, final);
        }

        private static void Head(Polygon arrow, Point tip, double ux, double uy, Size final)
        {
            var bx = tip.X - ux * Arrow;
            var by = tip.Y - uy * Arrow;
            arrow.Points = new PointCollection
            {
                tip,
                new Point(bx - uy * Arrow * 0.55, by + ux * Arrow * 0.55),
                new Point(bx + uy * Arrow * 0.55, by - ux * Arrow * 0.55),
            };
            arrow.Arrange(new Rect(0, 0, final.Width, final.Height));
        }

        private static Point Border(double cx, double cy, double ux, double uy, Size chip)
        {
            var hw = chip.Width / 2 + 2;
            var hh = chip.Height / 2 + 2;
            var t = Math.Min(Math.Abs(ux) < 1e-6 ? double.MaxValue : hw / Math.Abs(ux), Math.Abs(uy) < 1e-6 ? double.MaxValue : hh / Math.Abs(uy));
            return new Point(cx + ux * t, cy + uy * t);
        }
    }
}
