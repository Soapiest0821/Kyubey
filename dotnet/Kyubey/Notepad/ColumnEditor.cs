using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Notepad;

/// <summary>
/// 메모를 전체화면으로 폈을 때의 적는 칸 (Java 판 ColumnEditor 그대로) — 신문처럼 세로 단으로 나눠 흘려 쓴다.
/// 화면엔 단이 3개, 글이 넘치면 같은 크기 단을 오른쪽에 덧붙여 옆으로 스크롤한다 (위아래 스크롤은 없다, 휠도 옆으로).
///
/// 단마다 글 전체를 담은 칸을 하나씩 두고, 칸은 글 전체 높이로 세워 둔 채 단 창이 제 몫 줄만 잘라 보여준다.
/// 줄 가운데가 잘리지 않게 줄 단위로 끊는다. 캐럿이 지금 단 밖 줄로 나가면 그 줄이 있는 단으로 포커스를 넘긴다.
/// </summary>
public sealed class ColumnEditor : FxScroll
{
    private const int Visible = 3;
    private const double Gap = 10;
    /// <summary>단 판 테두리 + 안쪽 여백 (.notepad-page 의 border-width + padding)</summary>
    private const double Inset = 11;

    private readonly FxTextArea source;
    private readonly Action<FxTextArea> setup;
    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal };
    private readonly List<Column> columns = new();
    private readonly List<double> starts = new();
    private double pageW, innerW, innerH, viewH;
    private Column? focused;
    private bool composing;
    private bool syncing;
    private Action? pending;

    public ColumnEditor(FxTextArea source, Action<FxTextArea> setup) : base(null, "notepad-columns")
    {
        this.source = source;
        this.setup = setup;
        Content = row;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        SizeChanged += (_, _) => Relayout();
        Loaded += (_, _) => Relayout();
        source.TextChanged += (_, _) =>
        {
            if (syncing)
                return;
            syncing = true;
            foreach (var c in columns)
            {
                if (c.Area.Text != source.Text)
                    c.Area.Text = source.Text;
            }
            syncing = false;
            if (IsLoaded)
                Dispatcher.BeginInvoke(Relayout, System.Windows.Threading.DispatcherPriority.Loaded);
        };
        // 위아래 휠도 옆으로 — 칸까지 내려가기 전에 가로챈다
        PreviewMouseWheel += (_, e) =>
        {
            ScrollToHorizontalOffset(HorizontalOffset - e.Delta);
            e.Handled = true;
        };
    }

    /// <summary>지금 쓰는 단의 칸 — 아직 단이 없으면 null</summary>
    public FxTextArea? Current => focused?.Area ?? (columns.Count > 0 ? columns[0].Area : null);

    /// <summary>캐럿(과 선택)을 그 줄이 있는 단에 두고 포커스를 준다</summary>
    public void FocusAt(int anchor, int caret)
    {
        if (starts.Count == 0)
        {
            pending = () => FocusAt(anchor, caret);
            return;
        }
        var target = columns[ColumnOf(LineTop(caret))];
        Select(target.Area, anchor, caret);
        target.Area.Focus();
        Reveal(target);
    }

    private static void Select(TextBox box, int anchor, int caret)
    {
        var start = Math.Min(anchor, caret);
        box.Select(start, Math.Abs(caret - anchor));
        box.CaretIndex = caret;
    }

    // ── 배치 ──

    private void Relayout()
    {
        if (!IsLoaded || ViewportWidth <= 0 && ActualWidth <= 0)
            return;
        var viewW = ActualWidth;
        viewH = ActualHeight;
        if (viewW <= 0 || viewH <= 0)
            return;
        pageW = (viewW - Gap * (Visible - 1)) / Visible;
        innerW = Math.Max(1, pageW - 2 * Inset);
        innerH = Math.Max(1, viewH - 2 * Inset - 8);

        if (columns.Count == 0)
            AddColumn();
        var first = columns[0].Area;
        first.Width = innerW;
        first.Height = double.NaN;
        first.Measure(new Size(innerW, double.PositiveInfinity));
        first.Arrange(new Rect(0, 0, innerW, first.DesiredSize.Height));
        first.UpdateLayout();
        var total = TotalHeight(first);

        starts.Clear();
        starts.Add(0.0);
        var y = 0.0;
        var guard = 0;
        while (y + innerH < total && guard++ < 500)
        {
            y = CutAt(y);
            starts.Add(y);
        }

        var count = Math.Max(Visible, starts.Count);
        while (columns.Count < count)
            AddColumn();
        while (columns.Count > count)
            RemoveColumn();

        var areaH = total + innerH;
        for (var i = 0; i < columns.Count; i++)
        {
            var c = columns[i];
            var top = i < starts.Count ? starts[i] : total;
            var end = i + 1 < starts.Count ? starts[i + 1] : top + innerH;
            c.Page.Width = pageW;
            c.Page.Height = viewH - 8;
            c.Page.Margin = new Thickness(0, 0, i < columns.Count - 1 ? Gap : 0, 0);
            c.Window.Width = innerW;
            c.Window.Height = innerH;
            c.Area.Width = innerW;
            c.Area.Height = areaH;
            Canvas.SetTop(c.Area, -top);
            c.Window.Clip = new RectangleGeometry(new Rect(0, 0, innerW, Math.Max(0, end - top)));
        }

        if (pending != null)
        {
            var run = pending;
            pending = null;
            Dispatcher.BeginInvoke(run);
        }
    }

    /// <summary>글 전체 높이 — 마지막 글자 줄의 밑변</summary>
    private static double TotalHeight(TextBox box)
    {
        var length = box.Text.Length;
        var last = box.GetRectFromCharacterIndex(length, true);
        if (last.IsEmpty)
            return box.ExtentHeight;
        return Math.Max(last.Bottom, box.ExtentHeight) - box.Padding.Top;
    }

    /// <summary>from 에서 시작한 단을 끊을 y — 단 밑변에 걸친 줄은 통째로 다음 단으로</summary>
    private double CutAt(double from)
    {
        var limit = from + innerH;
        var first = columns[0].Area;
        var index = first.GetCharacterIndexFromPoint(new Point(1, limit), true);
        var top = index < 0 ? limit : LineTop(index);
        return top > from ? Math.Min(top, limit) : limit;
    }

    /// <summary>index 글자가 놓인 줄의 위 y</summary>
    private double LineTop(int index)
    {
        var first = columns[0].Area;
        index = Math.Clamp(index, 0, first.Text.Length);
        var rect = first.GetRectFromCharacterIndex(index);
        return rect.IsEmpty ? 0 : Math.Max(0, rect.Top - first.Padding.Top);
    }

    private int ColumnOf(double y)
    {
        var at = 0;
        for (var i = 1; i < starts.Count; i++)
        {
            if (starts[i] <= y + 0.5)
                at = i;
        }
        return at;
    }

    private void Reveal(Column c)
    {
        var x = columns.IndexOf(c) * (pageW + Gap);
        if (x < HorizontalOffset)
            ScrollToHorizontalOffset(x);
        else if (x + pageW > HorizontalOffset + ActualWidth)
            ScrollToHorizontalOffset(x + pageW - ActualWidth);
    }

    // ── 단 ──

    private void AddColumn()
    {
        var c = new Column(this);
        columns.Add(c);
        row.Children.Add(c.Page);
    }

    private void RemoveColumn()
    {
        var c = columns[^1];
        columns.RemoveAt(columns.Count - 1);
        row.Children.Remove(c.Page);
        if (focused == c)
            focused = null;
    }

    /// <summary>캐럿이 지금 단 밖으로 나갔으면 그 줄이 있는 단으로 따라간다</summary>
    private void Follow()
    {
        if (focused == null || composing || Mouse.LeftButton == MouseButtonState.Pressed || starts.Count == 0)
            return;
        var area = focused.Area;
        var target = columns[ColumnOf(LineTop(area.CaretIndex))];
        if (target != focused)
        {
            var anchor = area.SelectionStart == area.CaretIndex ? area.SelectionStart + area.SelectionLength : area.SelectionStart;
            Select(target.Area, anchor, area.CaretIndex);
            target.Area.Focus();
        }
        Reveal(target);
    }

    private void CaretMoved(Column c)
    {
        if (focused != c)
            return;
        // 접을 때 원래 칸이 같은 자리에서 이어 쓰게
        source.Select(c.Area.SelectionStart, c.Area.SelectionLength);
        source.CaretIndex = c.Area.CaretIndex;
        Dispatcher.BeginInvoke(Follow, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>단 하나 — 둥근 판 안 창이 글 전체 높이 칸을 제 몫만큼 잘라 보인다</summary>
    private sealed class Column
    {
        public readonly FxTextArea Area = new("", "notepad-column");
        public readonly Canvas Window = new() { ClipToBounds = true };
        public readonly Border Page;

        public Column(ColumnEditor owner)
        {
            Area.Text = owner.source.Text;
            Area.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            Area.TextChanged += (_, _) =>
            {
                if (owner.syncing)
                    return;
                owner.syncing = true;
                owner.source.Text = Area.Text;
                foreach (var other in owner.columns)
                {
                    if (other != this && other.Area.Text != Area.Text)
                        other.Area.Text = Area.Text;
                }
                owner.syncing = false;
                owner.Dispatcher.BeginInvoke(owner.Relayout, System.Windows.Threading.DispatcherPriority.Loaded);
            };
            Area.GotKeyboardFocus += (_, _) =>
            {
                owner.focused = this;
                owner.CaretMoved(this);
            };
            Area.SelectionChanged += (_, _) => owner.CaretMoved(this);
            TextCompositionManager.AddPreviewTextInputStartHandler(Area, (_, _) => owner.composing = true);
            TextCompositionManager.AddPreviewTextInputUpdateHandler(Area, (_, e) => owner.composing = e.TextComposition.CompositionText.Length > 0);
            TextCompositionManager.AddTextInputHandler(Area, (_, _) => owner.composing = false);
            Area.PreviewMouseLeftButtonUp += (_, _) => owner.CaretMoved(this);
            Window.Children.Add(Area);
            Page = Css.Add(new Border { Child = Window }, "notepad-page");
            owner.setup(Area);
        }
    }
}
