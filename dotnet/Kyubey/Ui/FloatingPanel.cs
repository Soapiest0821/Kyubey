using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Ui;

/// <summary>
/// 목표 맵 · 메모를 크게 폈을 때 판 안 오른쪽 위에 뜨는 둥근 판 (Java 판 FloatingPanel 그대로).
///
/// 바탕은 위젯 창과 같은 반투명 색(.widget-root). 키는 얹힌 판 높이의 40%.
/// 위쪽 손잡이나 가장자리를 잡고 끌면 판 안에서 옮겨지고, 오른쪽 아래 꼭지점을 끌면 크기가 바뀐다
/// (왼쪽 위 자리는 그대로). 한 번 바꾸면 얹힌 판 높이를 더는 안 따른다.
/// </summary>
public class FloatingPanel : Border
{
    private const double HeightRatio = 0.4;
    private const double MinW = 160;
    private const double MinH = 120;
    private const double ResizerSize = 14;

    private readonly Grid layout = new();
    private readonly FxHBox grip = new();
    private readonly FxRegion resizer = new("float-resizer");
    private readonly TranslateTransform shift = new();
    private readonly bool fitContent;
    private bool resized;
    private FrameworkElement? host;

    private Point press;
    private double startX, startY, startW, startH;
    private bool dragging, resizing;

    public FloatingPanel(double width, Thickness margin, bool fitContent = false)
    {
        this.fitContent = fitContent;
        Css.Add(this, "widget-root", "float-panel");
        Width = width;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = margin;
        RenderTransform = shift;
        WindowDrag.SetNoDrag(this, true);

        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Child = layout;

        var bar = new FxRegion("float-grip-bar");
        Css.Add(grip, "float-grip");
        grip.Alignment = Pos.Center;
        grip.Add(bar);
        grip.Cursor = Cursors.SizeAll;
        grip.Margin = new Thickness(0, 0, 0, 4);
        layout.Children.Add(grip);

        resizer.Width = ResizerSize;
        resizer.Height = ResizerSize;
        resizer.HorizontalAlignment = HorizontalAlignment.Right;
        resizer.VerticalAlignment = VerticalAlignment.Bottom;
        resizer.Margin = new Thickness(0, 0, -8, -8);
        resizer.Cursor = Cursors.SizeNWSE;
        Grid.SetRowSpan(resizer, 2);
        Panel.SetZIndex(resizer, 10);
        layout.Children.Add(resizer);

        resizer.MouseLeftButtonDown += (_, e) =>
        {
            resizing = true;
            press = e.GetPosition(host);
            startW = ActualWidth;
            startH = ActualHeight;
            startX = shift.X;
            resizer.CaptureMouse();
            e.Handled = true;
        };
        resizer.MouseMove += (_, e) =>
        {
            if (!resizing || host == null)
                return;
            var now = e.GetPosition(host);
            var left = TranslatePoint(new Point(0, 0), host);
            var w = Clamp(startW + now.X - press.X, MinW, host.ActualWidth - left.X);
            var h = Clamp(startH + now.Y - press.Y, MinH, host.ActualHeight - left.Y);
            resized = true;
            Width = w;
            Height = h;
            MaxHeight = double.PositiveInfinity;
            // 오른쪽 위에 붙어 서서 넓어지면 왼쪽으로 자란다 — 그만큼 밀어 왼쪽 가장자리를 붙잡아 둔다
            shift.X = startX + (w - startW);
            e.Handled = true;
        };
        resizer.MouseLeftButtonUp += (_, e) =>
        {
            resizing = false;
            resizer.ReleaseMouseCapture();
            e.Handled = true;
        };

        MouseLeftButtonDown += (_, e) =>
        {
            dragging = OnHandle(e.OriginalSource as DependencyObject);
            if (!dragging || host == null)
                return;
            press = e.GetPosition(host);
            startX = shift.X;
            startY = shift.Y;
            CaptureMouse();
            e.Handled = true;
        };
        MouseMove += (_, e) =>
        {
            if (!dragging || host == null)
                return;
            var now = e.GetPosition(host);
            var x = startX + now.X - press.X;
            var y = startY + now.Y - press.Y;
            // 얹힌 판 밖으로 나가지 않게 — 놓인 자리(오른쪽 위 + 여백) 기준
            var baseLeft = host.ActualWidth - Margin.Right - ActualWidth;
            var baseTop = Margin.Top;
            shift.X = Clamp(x, -baseLeft, host.ActualWidth - ActualWidth - baseLeft);
            shift.Y = Clamp(y, -baseTop, host.ActualHeight - ActualHeight - baseTop);
            e.Handled = true;
        };
        MouseLeftButtonUp += (_, _) =>
        {
            if (dragging)
                ReleaseMouseCapture();
            dragging = false;
        };

        Loaded += (_, _) => Attach();
    }

    private void Attach()
    {
        var parent = VisualTreeHelper.GetParent(this) as FrameworkElement;
        if (parent == host)
            return;
        if (host != null)
            host.SizeChanged -= HostResized;
        host = parent;
        if (host != null)
            host.SizeChanged += HostResized;
        Follow();
    }

    private void HostResized(object sender, SizeChangedEventArgs e) => Follow();

    private void Follow()
    {
        if (fitContent || resized || host == null)
            return;
        Height = host.ActualHeight * HeightRatio;
    }

    /// <summary>안에 담을 것 — 손잡이 밑을 꽉 채운다</summary>
    public void SetContent(UIElement content)
    {
        foreach (var old in layout.Children.OfType<UIElement>().Where(c => c != grip && c != resizer).ToList())
            layout.Children.Remove(old);
        Grid.SetRow(content, 1);
        layout.Children.Insert(1, content);
    }

    /// <summary>옮겨둔 자리를 처음 자리(오른쪽 위)로</summary>
    public void ResetPosition()
    {
        shift.X = 0;
        shift.Y = 0;
    }

    /// <summary>누른 데가 손잡이거나 판 가장자리(안쪽 내용 밖)인지</summary>
    private bool OnHandle(DependencyObject? target)
    {
        if (target == this || target == layout)
            return true;
        return Visuals.Within(target, grip);
    }

    private static double Clamp(double v, double min, double max) => Math.Max(min, Math.Min(Math.Max(min, max), v));
}
