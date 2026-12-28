using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>
/// JavaFX VBox / HBox. 바탕 · 테두리는 CSS 로 칠하게 Border 이고, 안에 줄 세우는 판을 품는다.
///
/// JavaFX 처럼: 자식 사이 spacing, 정렬(Pos), Grow 를 켠 자식이 남는 자리를 나눠 가진다.
/// 가로지르는 쪽(VBox 의 가로)은 자식을 늘려 채운다(fillWidth) — 단, 이름표 · 단추 같은 건
/// JavaFX 처럼 제 크기를 지킨다 (MaxWidth 를 double.MaxValue 로 주면 늘어난다).
/// </summary>
public class FxBox : Border
{
    public SpacingPanel Panel { get; }

    public FxBox(Orientation orientation, double spacing, params UIElement[] children)
    {
        Panel = new SpacingPanel { Orientation = orientation, Spacing = spacing };
        Child = Panel;
        foreach (var c in children)
            Panel.Children.Add(c);
    }

    public UIElementCollection Children => Panel.Children;

    public double Spacing
    {
        get => Panel.Spacing;
        set => Panel.Spacing = value;
    }

    public Pos Alignment
    {
        get => Panel.Alignment;
        set => Panel.Alignment = value;
    }

    /// <summary>VBox.setFillWidth / HBox.setFillHeight</summary>
    public bool Fill
    {
        get => Panel.Fill;
        set => Panel.Fill = value;
    }

    public FxBox Add(params UIElement[] children)
    {
        foreach (var c in children)
            Panel.Children.Add(c);
        return this;
    }

    /// <summary>HBox.setHgrow(child, ALWAYS) / VBox.setVgrow</summary>
    public static readonly DependencyProperty GrowProperty = DependencyProperty.RegisterAttached(
        "Grow", typeof(bool), typeof(FxBox), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static void SetGrow(UIElement e, bool v) => e.SetValue(GrowProperty, v);
    public static bool GetGrow(UIElement e) => (bool)e.GetValue(GrowProperty);

    /// <summary>줄 세우는 쪽 기준 길이 (setPrefWidth(0) 처럼) — 늘어나는 몫은 Grow 로 나눈다</summary>
    public static readonly DependencyProperty BasisProperty = DependencyProperty.RegisterAttached(
        "Basis", typeof(double), typeof(FxBox), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static void SetBasis(UIElement e, double v) => e.SetValue(BasisProperty, v);
    public static double GetBasis(UIElement e) => (double)e.GetValue(BasisProperty);

    /// <summary>VBox.setMargin / HBox.setMargin</summary>
    public static void SetMargin(FrameworkElement e, Thickness margin) => e.Margin = margin;
}

public class FxVBox : FxBox
{
    public FxVBox(double spacing = 0, params UIElement[] children) : base(Orientation.Vertical, spacing, children) { }

    public FxVBox(params UIElement[] children) : base(Orientation.Vertical, 0, children) { }
}

public class FxHBox : FxBox
{
    public FxHBox(double spacing = 0, params UIElement[] children) : base(Orientation.Horizontal, spacing, children) { }

    public FxHBox(params UIElement[] children) : base(Orientation.Horizontal, 0, children) { }
}

/// <summary>VBox · HBox 의 속 — 줄 세우기</summary>
public sealed class SpacingPanel : Panel
{
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(SpacingPanel), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public Orientation Orientation { get; set; }

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private Pos alignment = Pos.TopLeft;

    public Pos Alignment
    {
        get => alignment;
        set
        {
            alignment = value;
            InvalidateArrange();
        }
    }

    private bool fill = true;

    public bool Fill
    {
        get => fill;
        set
        {
            fill = value;
            InvalidateArrange();
        }
    }

    private bool Vertical => Orientation == Orientation.Vertical;

    private IEnumerable<UIElement> Visible => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed);

    /// <summary>JavaFX 의 Labeled(이름표 · 단추 · 체크) 는 가로지르는 쪽으로 안 늘어난다</summary>
    private static bool Stretches(UIElement child, bool vertical)
    {
        if (child is not FrameworkElement fe)
            return true;
        var max = vertical ? fe.MaxWidth : fe.MaxHeight;
        if (max >= double.MaxValue && !double.IsPositiveInfinity(max))
            return true;
        if (fe is FxLabel or FxCheckBox or Image)
            return false;
        var align = vertical ? (int)fe.HorizontalAlignment : (int)fe.VerticalAlignment;
        // 코드가 Stretch 말고 다른 정렬을 줬으면 그걸 따른다
        return align == 3;
    }

    protected override Size MeasureOverride(Size available)
    {
        var children = Visible.ToList();
        double main = 0, cross = 0;
        var crossAvail = Vertical ? available.Width : available.Height;
        var limitAvail = Vertical ? available.Height : available.Width;
        var growers = children.Where(FxBox.GetGrow).ToList();
        var spacing = Spacing * Math.Max(0, children.Count - 1);
        // 원하는 크기는 끝없는 자리에서 잰다 (JavaFX 의 pref). 단 늘어나는 칸(grow)은 나머지 칸이 쓰고 남은 자리로 잰다 —
        // 그 안의 스크롤 판을 끝없는(또는 실제보다 넓은) 자리로 쟀다가 밑에서 줄여 다시 재면, 잴 때마다 스크롤바가
        // 꺼졌다 켜지며 서로를 다시 재게 만들어 레이아웃이 끝없이 돈다 (목표 화면이 그릴 때마다 0.5초씩 굳었다)
        void MeasureChild(UIElement child, double mainAvail)
        {
            child.Measure(Vertical ? new Size(crossAvail, mainAvail) : new Size(mainAvail, crossAvail));
            var d = child.DesiredSize;
            main += Vertical ? d.Height : d.Width;
            cross = Math.Max(cross, Vertical ? d.Width : d.Height);
        }
        foreach (var child in children.Where(c => !FxBox.GetGrow(c)))
            MeasureChild(child, double.PositiveInfinity);
        var left = double.IsInfinity(limitAvail) ? double.PositiveInfinity : Math.Max(0, limitAvail - main - spacing);
        foreach (var child in growers)
            MeasureChild(child, double.IsInfinity(left) ? left : left / growers.Count);
        main += spacing;

        // 자리가 모자라면 JavaFX 처럼 줄여서 다시 잰다 — 늘어나는 칸(grow)부터 최소 크기까지, 그래도 모자라면 나머지도 고르게.
        // WPF 는 잰 크기보다 작게 놓지 않고 잘라버려서, 스크롤 판처럼 속이 큰 게 옆 칸들을 창 밖으로 밀어낸다
        var limit = Vertical ? available.Height : available.Width;
        if (!double.IsInfinity(limit) && main - limit > 0.5)
        {
            var lens = children.Select(c => Vertical ? c.DesiredSize.Height : c.DesiredSize.Width).ToArray();
            var deficit = main - limit;
            double Min(UIElement c) => c is FrameworkElement fe ? (Vertical ? fe.MinHeight : fe.MinWidth) : 0;
            foreach (var growOnly in new[] { true, false })
            {
                var room = children.Select((c, i) => (!growOnly || FxBox.GetGrow(c)) ? Math.Max(0, lens[i] - Min(c)) : 0).ToArray();
                var total = room.Sum();
                if (total <= 0)
                    continue;
                var take = Math.Min(deficit, total);
                for (var i = 0; i < lens.Length; i++)
                    lens[i] -= take * room[i] / total;
                deficit -= take;
                if (deficit <= 0.5)
                    break;
            }
            main = 0;
            cross = 0;
            for (var i = 0; i < children.Count; i++)
            {
                var child = children[i];
                // 안 줄인 칸은 다시 재지 않는다 — 잴 자리가 바뀌면 그 안의 스크롤 판이 또 흔들린다
                var had = Vertical ? child.DesiredSize.Height : child.DesiredSize.Width;
                if (Math.Abs(had - lens[i]) > 0.5)
                    child.Measure(Vertical ? new Size(crossAvail, lens[i]) : new Size(lens[i], crossAvail));
                var d = child.DesiredSize;
                main += Vertical ? d.Height : d.Width;
                cross = Math.Max(cross, Vertical ? d.Width : d.Height);
            }
            main += Spacing * Math.Max(0, children.Count - 1);
        }
        return Vertical ? new Size(cross, main) : new Size(main, cross);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var children = Visible.ToList();
        var mainSize = Vertical ? final.Height : final.Width;
        var crossSize = Vertical ? final.Width : final.Height;
        double Main(UIElement c) => !double.IsNaN(FxBox.GetBasis(c)) ? FxBox.GetBasis(c) : Vertical ? c.DesiredSize.Height : c.DesiredSize.Width;
        var used = children.Sum(Main) + Spacing * Math.Max(0, children.Count - 1);
        var growers = children.Where(c => FxBox.GetGrow(c)).ToList();
        var extra = Math.Max(0, mainSize - used);
        var share = growers.Count > 0 ? extra / growers.Count : 0;
        var offset = growers.Count > 0 ? 0 : extra * (Vertical ? alignment.VFactor() : alignment.HFactor());

        // 자리가 모자라면 JavaFX 처럼 줄인다 — 늘어나는 칸(grow)부터 최소 크기까지, 그래도 모자라면 나머지도 고르게.
        // (스크롤 판처럼 속이 큰 건 원하는 크기가 끝없이 커서, 안 줄이면 옆 칸들을 창 밖으로 밀어낸다)
        var lens = children.Select(c => Main(c) + (FxBox.GetGrow(c) ? share : 0)).ToArray();
        var deficit = used - mainSize;
        if (deficit > 0.5)
        {
            double Min(UIElement c) => c is FrameworkElement fe ? (Vertical ? fe.MinHeight : fe.MinWidth) : 0;
            foreach (var growOnly in new[] { true, false })
            {
                var room = children.Select((c, i) => (!growOnly || FxBox.GetGrow(c)) ? Math.Max(0, lens[i] - Min(c)) : 0).ToArray();
                var total = room.Sum();
                if (total <= 0)
                    continue;
                var take = Math.Min(deficit, total);
                for (var i = 0; i < lens.Length; i++)
                    lens[i] -= take * room[i] / total;
                deficit -= take;
                if (deficit <= 0.5)
                    break;
            }
        }

        var at = offset;
        var index = 0;
        foreach (var child in children)
        {
            var d = child.DesiredSize;
            var len = lens[index++];
            var crossLen = Vertical ? d.Width : d.Height;
            if (fill && Stretches(child, Vertical))
                crossLen = crossSize;
            crossLen = Math.Min(crossLen, crossSize);
            var crossAt = (crossSize - crossLen) * (Vertical ? alignment.HFactor() : alignment.VFactor());
            child.Arrange(Vertical ? new Rect(crossAt, at, crossLen, len) : new Rect(at, crossAt, len, crossLen));
            at += len + Spacing;
        }
        return final;
    }
}

/// <summary>JavaFX StackPane — 자식을 겹쳐 세운다. 자리는 자식마다 StackPane.setAlignment 처럼 (기본 가운데)</summary>
public class FxStack : Border
{
    public Grid Grid { get; } = new();

    public FxStack(params UIElement[] children)
    {
        Child = Grid;
        foreach (var c in children)
            Add(c);
    }

    public UIElementCollection Children => Grid.Children;

    public FxStack Add(UIElement child)
    {
        Grid.Children.Add(child);
        return this;
    }

    /// <summary>StackPane.setAlignment(child, pos)</summary>
    public static void SetAlignment(FrameworkElement child, Pos pos)
    {
        child.HorizontalAlignment = pos.Horizontal();
        child.VerticalAlignment = pos.Vertical();
    }
}

/// <summary>JavaFX BorderPane — 위 · 아래 · 왼 · 오른 · 가운데</summary>
public class FxBorderPane : Border
{
    private readonly Grid grid = new();
    private UIElement? top, bottom, left, right, center;

    public FxBorderPane()
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Child = grid;
    }

    public UIElement? Top { get => top; set => Place(ref top, value, 0, 0, 3); }
    public UIElement? Bottom { get => bottom; set => Place(ref bottom, value, 2, 0, 3); }
    public UIElement? Left { get => left; set => Place(ref left, value, 1, 0, 1); }
    public UIElement? Right { get => right; set => Place(ref right, value, 1, 2, 1); }

    public UIElement? Center
    {
        get => center;
        set
        {
            var was = center;
            Place(ref center, value, 1, 1, 1);
            if (was != value)
                CenterChanged?.Invoke(was, value);
        }
    }

    public event Action<UIElement?, UIElement?>? CenterChanged;

    private void Place(ref UIElement? slot, UIElement? value, int row, int col, int span)
    {
        if (slot == value)
            return;
        if (slot != null)
            grid.Children.Remove(slot);
        slot = value;
        if (value == null)
            return;
        if (value is FrameworkElement fe && fe.Parent is Panel old)
            old.Children.Remove(value);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, col);
        Grid.SetColumnSpan(value, span);
        grid.Children.Add(value);
    }
}

/// <summary>JavaFX Region / Pane — 빈 자리나 칠한 판</summary>
public class FxRegion : Border
{
    public FxRegion(params string[] classes)
    {
        if (classes.Length > 0)
            Css.Add(this, classes);
    }

    /// <summary>HBox 안에서 남는 자리를 차지하는 빈 칸 (Region + Hgrow)</summary>
    public static FxRegion Spacer()
    {
        var r = new FxRegion();
        FxBox.SetGrow(r, true);
        return r;
    }
}

/// <summary>JavaFX Pane — 자식을 놓아준 자리 그대로 (layoutX/Y) 둔다</summary>
public class FxPane : Canvas
{
}

public static class Visuals
{
    /// <summary>요소 위쪽으로 T 를 찾는다</summary>
    public static T? Ancestor<T>(DependencyObject? d) where T : class
    {
        for (var p = d; p != null; p = p is Visual ? VisualTreeHelper.GetParent(p) ?? LogicalTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
        {
            if (p is T t)
                return t;
        }
        return null;
    }

    /// <summary>a 가 b 안(또는 b 자신)인가</summary>
    public static bool Within(DependencyObject? a, DependencyObject b)
    {
        for (var p = a; p != null; p = p is Visual ? VisualTreeHelper.GetParent(p) ?? LogicalTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
        {
            if (p == b)
                return true;
        }
        return false;
    }
}
