using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Kyubey.Fx.Styling;

/// <summary>
/// -fx-border-style: segments(선, 틈) — 점선 테두리. WPF Border 는 점선을 못 그려서
/// 테두리는 비우고 그 자리에 점선 네모를 덧그린다.
/// </summary>
internal sealed class DashAdorner : Adorner
{
    private Pen pen;
    private double radius;

    private DashAdorner(UIElement target, Pen pen, double radius) : base(target)
    {
        this.pen = pen;
        this.radius = radius;
        IsHitTestVisible = false;
    }

    private static readonly DependencyProperty AdornerProperty = DependencyProperty.RegisterAttached(
        "DashAdornerRef", typeof(DashAdorner), typeof(DashAdorner), new PropertyMetadata(null));

    public static void Apply(FrameworkElement e, CssStyle style)
    {
        var dash = style["-fx-border-style"];
        var existing = e.GetValue(AdornerProperty) as DashAdorner;
        if (dash == null || !dash.Trim().StartsWith("segments(") || e is not Border border)
        {
            if (existing != null)
            {
                AdornerLayer.GetAdornerLayer(e)?.Remove(existing);
                e.ClearValue(AdornerProperty);
            }
            return;
        }
        var args = CssValues.Args(dash.Trim()).Select(a => CssValues.Size(a) ?? 4).ToArray();
        var width = Math.Max(0.5, CssValues.Insets(style["-fx-border-width"])?.Top ?? 1);
        var brush = CssValues.BorderPaint(style["-fx-border-color"]).brush ?? border.BorderBrush ?? Brushes.Gray;
        var pen = new Pen(brush, width) { DashStyle = new DashStyle(args.Select(a => a / width), 0) };
        pen.Freeze();
        var radius = border.CornerRadius.TopLeft;
        // 실선 테두리는 걷는다 — 점선만 남게
        border.BorderThickness = new Thickness(0);

        if (existing != null)
        {
            existing.pen = pen;
            existing.radius = radius;
            existing.InvalidateVisual();
            return;
        }
        void Attach()
        {
            var layer = AdornerLayer.GetAdornerLayer(e);
            if (layer == null || e.GetValue(AdornerProperty) is DashAdorner)
                return;
            var adorner = new DashAdorner(e, pen, radius);
            e.SetValue(AdornerProperty, adorner);
            layer.Add(adorner);
        }
        if (e.IsLoaded)
            Attach();
        else
            e.Loaded += (_, _) => Attach();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = AdornedElement.RenderSize;
        var half = pen.Thickness / 2;
        dc.DrawRoundedRectangle(null, pen, new Rect(half, half, Math.Max(0, size.Width - pen.Thickness), Math.Max(0, size.Height - pen.Thickness)), radius, radius);
    }
}
