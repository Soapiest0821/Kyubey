using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>JavaFX Tooltip — modena 기본 모양 (어두운 반투명 바탕 · 흰 글씨)</summary>
public static class FxTooltip
{
    public static void Install(FrameworkElement target, string text) => Install(target, () => text);

    /// <summary>뜰 때마다 글자를 새로 정한다</summary>
    public static void Install(FrameworkElement target, Func<string> text)
    {
        var block = new TextBlock { Foreground = Brushes.White, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 };
        var tip = new ToolTip
        {
            Content = block,
            Background = new SolidColorBrush(Color.FromArgb(0xcc, 0x1e, 0x1e, 0x1e)),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 4, 8, 4),
            HasDropShadow = false,
        };
        tip.Template = RoundTemplate();
        tip.Opened += (_, _) => block.Text = text();
        ToolTipService.SetInitialShowDelay(target, 700);
        target.ToolTip = tip;
    }

    private static ControlTemplate? template;

    private static ControlTemplate RoundTemplate()
    {
        if (template != null)
            return template;
        template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ToolTip">
                <Border Background="{TemplateBinding Background}" CornerRadius="6" Padding="{TemplateBinding Padding}">
                    <ContentPresenter />
                </Border>
            </ControlTemplate>
            """);
        return template;
    }
}

/// <summary>JavaFX ToggleGroup — 묶인 것 중 하나만 고른다</summary>
public sealed class FxToggleGroup
{
    private readonly List<IFxToggle> toggles = new();

    /// <summary>고른 게 바뀌면 (못 고른 채면 null)</summary>
    public event Action<IFxToggle?>? Changed;

    public IFxToggle? Selected => toggles.FirstOrDefault(t => t.IsSelected);

    public IReadOnlyList<IFxToggle> Toggles => toggles;

    internal void Join(IFxToggle toggle) => toggles.Add(toggle);

    internal void Picked(IFxToggle picked)
    {
        foreach (var t in toggles)
        {
            if (t != picked && t.IsSelected)
                t.SetSelectedQuiet(false);
        }
        Changed?.Invoke(picked);
    }

    internal void Cleared() => Changed?.Invoke(Selected);
}

public interface IFxToggle
{
    bool IsSelected { get; set; }
    object? UserData { get; set; }
    void SetSelectedQuiet(bool on);
}

/// <summary>JavaFX ToggleButton — 누르면 :selected 가 켜졌다 꺼졌다. 무리에 들면 하나만</summary>
public class FxToggleButton : FxButton, IFxToggle
{
    private bool selected;
    private FxToggleGroup? group;

    public object? UserData { get; set; }

    /// <summary>무리 안에서 이미 골라진 걸 다시 눌러 풀 수 있는지 (JavaFX ToggleButton 은 된다)</summary>
    public bool AllowDeselect { get; set; } = true;

    public event Action<bool>? SelectedChanged;

    public FxToggleButton(string text = "", params string[] classes) : base(text, new[] { "toggle-button" }.Concat(classes).ToArray())
    {
        Click += () =>
        {
            if (selected && group != null && !AllowDeselect)
                return;
            IsSelected = !selected;
        };
    }

    public FxToggleGroup? Group
    {
        get => group;
        set
        {
            group = value;
            group?.Join(this);
        }
    }

    public bool IsSelected
    {
        get => selected;
        set
        {
            if (selected == value)
                return;
            SetSelectedQuiet(value);
            if (value)
                group?.Picked(this);
            else
                group?.Cleared();
            SelectedChanged?.Invoke(value);
        }
    }

    public void SetSelectedQuiet(bool on)
    {
        selected = on;
        Css.SetPseudo(this, "selected", on);
    }
}

/// <summary>JavaFX RadioButton — 동그라미 + 글자. 무리 안에서 하나만</summary>
public class FxRadioButton : FxLabel, IFxToggle
{
    private readonly Border dot = new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1) };
    private readonly Border inner = new() { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private bool selected;
    private FxToggleGroup? group;

    public object? UserData { get; set; }

    public event Action<bool>? SelectedChanged;

    public FxRadioButton(string text = "", params string[] classes) : base(text, new[] { "radio-button" }.Concat(classes).ToArray())
    {
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        dot.Child = inner;
        Graphic = dot;
        GraphicTextGap = 6;
        Refresh();
    }

    public FxToggleGroup? Group
    {
        get => group;
        set
        {
            group = value;
            group?.Join(this);
        }
    }

    public bool IsSelected
    {
        get => selected;
        set
        {
            if (selected == value)
                return;
            SetSelectedQuiet(value);
            if (value)
                group?.Picked(this);
            SelectedChanged?.Invoke(value);
        }
    }

    public void SetSelectedQuiet(bool on)
    {
        selected = on;
        Css.SetPseudo(this, "selected", on);
        Refresh();
    }

    private void Refresh()
    {
        var accent = CssValues.ColorOf(StyleSheets.Swap("#ff69a0")) ?? Colors.HotPink;
        dot.Background = new SolidColorBrush(Color.FromArgb(0xb3, 0xff, 0xff, 0xff));
        dot.BorderBrush = new SolidColorBrush(Color.FromArgb(0xcc, accent.R, accent.G, accent.B));
        inner.Background = selected ? new SolidColorBrush(accent) : Brushes.Transparent;
    }

    public override void ApplyCss(CssStyle style)
    {
        base.ApplyCss(style);
        Refresh();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsEnabled)
            return;
        e.Handled = true;
        IsSelected = true;
    }
}

/// <summary>JavaFX FlowPane — 줄이 차면 다음 줄로 (가로 간격 hgap · 세로 간격 vgap)</summary>
public sealed class FxFlowPane : Border
{
    public FlowPanel Panel { get; } = new();

    public FxFlowPane(double hgap = 0, double vgap = 0, params UIElement[] children)
    {
        Panel.HGap = hgap;
        Panel.VGap = vgap;
        Child = Panel;
        foreach (var c in children)
            Panel.Children.Add(c);
    }

    public UIElementCollection Children => Panel.Children;

    public Pos Alignment
    {
        set => Panel.Alignment = value;
    }

    /// <summary>setPrefWrapLength — 이 너비에서 줄을 꺾는다</summary>
    public double WrapLength
    {
        set => Panel.WrapLength = value;
    }
}

public sealed class FlowPanel : Panel
{
    public double HGap { get; set; }
    public double VGap { get; set; }
    public Pos Alignment { get; set; } = Pos.TopLeft;
    public double WrapLength { get; set; } = double.NaN;

    protected override Size MeasureOverride(Size available)
    {
        var limit = !double.IsNaN(WrapLength) ? Math.Min(WrapLength, available.Width) : available.Width;
        double x = 0, y = 0, rowH = 0, widest = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed)
                continue;
            child.Measure(new Size(limit, double.PositiveInfinity));
            var d = child.DesiredSize;
            if (x > 0 && x + d.Width > limit)
            {
                y += rowH + VGap;
                x = 0;
                rowH = 0;
            }
            x += d.Width + HGap;
            rowH = Math.Max(rowH, d.Height);
            widest = Math.Max(widest, x - HGap);
        }
        return new Size(double.IsInfinity(limit) ? widest : Math.Min(widest, limit), y + rowH);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var rows = new List<List<UIElement>>();
        var row = new List<UIElement>();
        double x = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed)
                continue;
            var w = child.DesiredSize.Width;
            if (row.Count > 0 && x + w > final.Width)
            {
                rows.Add(row);
                row = new List<UIElement>();
                x = 0;
            }
            row.Add(child);
            x += w + HGap;
        }
        if (row.Count > 0)
            rows.Add(row);

        double y = 0;
        foreach (var r in rows)
        {
            var width = r.Sum(c => c.DesiredSize.Width) + HGap * (r.Count - 1);
            var height = r.Max(c => c.DesiredSize.Height);
            var at = (final.Width - width) * Alignment.HFactor();
            foreach (var c in r)
            {
                var dy = (height - c.DesiredSize.Height) * Alignment.VFactor();
                c.Arrange(new Rect(at, y + dy, c.DesiredSize.Width, c.DesiredSize.Height));
                at += c.DesiredSize.Width + HGap;
            }
            y += height + VGap;
        }
        return final;
    }
}

/// <summary>JavaFX ImageView 만드는 곳</summary>
public static class FxImages
{
    private static readonly Dictionary<string, BitmapImage?> cache = new();

    /// <summary>파일 그림. 못 읽으면 null. decodeHeight 를 주면 그 키로 줄여 읽는다</summary>
    public static BitmapImage? Load(string path, int decodeHeight = 0)
    {
        var key = path + "|" + decodeHeight;
        try
        {
            var info = new System.IO.FileInfo(path);
            if (!info.Exists)
                return null;
            key += "|" + info.LastWriteTimeUtc.Ticks + "|" + info.Length;
            if (cache.TryGetValue(key, out var hit))
                return hit;
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(info.FullName);
            if (decodeHeight > 0)
                image.DecodePixelHeight = decodeHeight;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            cache[key] = image;
            return image;
        }
        catch (Exception)
        {
            cache[key] = null;
            return null;
        }
    }

    public static Image View(ImageSource? source, double width = double.NaN, double height = double.NaN)
    {
        var view = new Image { Source = source, Stretch = Stretch.Uniform };
        if (!double.IsNaN(width))
            view.Width = width;
        if (!double.IsNaN(height))
            view.Height = height;
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
        return view;
    }
}

/// <summary>JavaFX Separator — 가로 줄</summary>
public sealed class FxSeparator : Border
{
    public FxSeparator(params string[] classes)
    {
        Height = 1;
        Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0));
        Margin = new Thickness(0, 4, 0, 4);
        Css.Add(this, new[] { "separator" }.Concat(classes).ToArray());
    }
}

/// <summary>JavaFX Text / TextFlow — 여러 색 · 굵기의 글을 한 덩어리로 이어 쓴다</summary>
public class FxTextFlow : TextBlock
{
    public FxTextFlow(params string[] classes)
    {
        TextWrapping = TextWrapping.Wrap;
        if (classes.Length > 0)
            Css.Add(this, classes);
    }

    public Run AddText(string text, Brush? fill = null, FontWeight? weight = null)
    {
        var run = new Run(text);
        if (fill != null)
            run.Foreground = fill;
        if (weight != null)
            run.FontWeight = weight.Value;
        Inlines.Add(run);
        return run;
    }

    public void AddNode(UIElement element) => Inlines.Add(new InlineUIContainer(element) { BaselineAlignment = BaselineAlignment.Center });
}

/// <summary>JavaFX Popup — 창 위에 뜨는 판 (자동으로 닫히는지 고른다)</summary>
public sealed class FxPopup
{
    private readonly Popup popup = new() { AllowsTransparency = true, Placement = PlacementMode.Absolute, PopupAnimation = PopupAnimation.None };

    public FxPopup(FrameworkElement content, bool autoHide = true)
    {
        popup.Child = content;
        popup.StaysOpen = !autoHide;
        popup.Closed += (_, _) => Hidden?.Invoke();
    }

    public event Action? Hidden;

    public bool IsShowing => popup.IsOpen;

    public FrameworkElement Content => (FrameworkElement)popup.Child;

    public void Show(FrameworkElement owner, double screenX, double screenY)
    {
        var window = Window.GetWindow(owner);
        if (window != null)
            Css.SetSheet(Content, Css.GetSheet(window));
        Content.SetValue(TextElement.FontFamilyProperty, owner.GetValue(TextElement.FontFamilyProperty));
        popup.PlacementTarget = owner;
        popup.HorizontalOffset = screenX;
        popup.VerticalOffset = screenY;
        popup.IsOpen = true;
        Css.RestyleTree(Content);
    }

    public void Move(double screenX, double screenY)
    {
        popup.HorizontalOffset = screenX;
        popup.VerticalOffset = screenY;
    }

    public void Hide() => popup.IsOpen = false;
}
