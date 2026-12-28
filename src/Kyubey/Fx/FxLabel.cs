using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>
/// JavaFX Label. 바탕 · 테두리 · 여백은 CSS 가 이 Border 에, 글자색 · 글꼴은 안쪽 글자로 물려준다.
/// Graphic 을 주면 글자 왼쪽(ContentDisplay)에 세운다.
/// </summary>
public class FxLabel : Border, ICssTarget
{
    protected readonly TextBlock text = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DockPanel row = new() { LastChildFill = true };
    private UIElement? graphic;
    private double graphicGap = 4;

    public FxLabel(string text = "", params string[] classes)
    {
        this.text.Text = text;
        row.Children.Add(this.text);
        Child = row;
        // 안쪽 글자도 JavaFX 처럼 .text 로 잡힌다 (.todo-text-struck .text 같은 규칙)
        Css.Add(this.text, "text");
        Css.Add(this, new[] { "label" }.Concat(classes).ToArray());
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
    }

    public string Text
    {
        get => text.Text;
        set
        {
            text.Text = value ?? "";
            Arrange();
        }
    }

    public TextBlock TextBlock => text;

    /// <summary>setWrapText(true)</summary>
    public bool WrapText
    {
        get => text.TextWrapping == TextWrapping.Wrap;
        set
        {
            text.TextWrapping = value ? TextWrapping.Wrap : TextWrapping.NoWrap;
            text.TextTrimming = value ? TextTrimming.None : TextTrimming.CharacterEllipsis;
        }
    }

    /// <summary>글자를 어느 쪽에 붙일지 (setAlignment / setTextAlignment)</summary>
    public TextAlignment TextAlignment
    {
        get => text.TextAlignment;
        set => text.TextAlignment = value;
    }

    public Pos Alignment
    {
        set
        {
            row.HorizontalAlignment = value.Horizontal();
            row.VerticalAlignment = value.Vertical();
            text.TextAlignment = value.Horizontal() switch
            {
                HorizontalAlignment.Right => TextAlignment.Right,
                HorizontalAlignment.Center => TextAlignment.Center,
                _ => TextAlignment.Left,
            };
        }
    }

    public UIElement? Graphic
    {
        get => graphic;
        set
        {
            if (graphic != null)
                row.Children.Remove(graphic);
            graphic = value;
            if (value is FrameworkElement { Parent: Panel old })
                old.Children.Remove(value);
            Arrange();
        }
    }

    private bool graphicOnly;

    /// <summary>
    /// 글자 · 그림 자리를 다시 잡는다. 글자가 없으면(그림만) 그림이 남는 자리를 다 채운다 — 목록 줄을 통째로 그린 그림 같은 것.
    /// 글자가 있으면 그림은 글자 왼쪽에 붙는다.
    /// </summary>
    private void Arrange()
    {
        var alone = graphic != null && (graphicOnly || string.IsNullOrEmpty(text.Text));
        text.Visibility = alone || graphicOnly ? Visibility.Collapsed : Visibility.Visible;
        if (graphic == null)
            return;
        row.Children.Remove(graphic);
        if (graphic is FrameworkElement fe)
        {
            if (!alone)
                fe.VerticalAlignment = VerticalAlignment.Center;
            fe.Margin = new Thickness(0, 0, alone ? 0 : graphicGap, 0);
        }
        if (alone)
        {
            // 마지막 자식이 남는 자리를 채운다 (LastChildFill)
            row.Children.Add(graphic);
        }
        else
        {
            DockPanel.SetDock(graphic, Dock.Left);
            row.Children.Insert(0, graphic);
        }
    }

    /// <summary>setGraphicTextGap</summary>
    public double GraphicTextGap
    {
        get => graphicGap;
        set
        {
            graphicGap = value;
            Arrange();
        }
    }

    /// <summary>글자만 숨기고 그림만 세우기 (ContentDisplay.GRAPHIC_ONLY)</summary>
    public bool GraphicOnly
    {
        set
        {
            graphicOnly = value;
            Arrange();
        }
    }

    public virtual void ApplyCss(CssStyle style)
    {
        var decorations = new TextDecorationCollection();
        if (style["-fx-underline"] == "true")
            decorations.Add(TextDecorations.Underline);
        if (style["-fx-strikethrough"] == "true")
            decorations.Add(TextDecorations.Strikethrough);
        // 안쪽 글자(.text)에 걸린 규칙이 있으면 그쪽이 정한다
        if (decorations.Count > 0)
            text.TextDecorations = decorations;
        else if (!Css.StyleOf(text).Has("-fx-strikethrough") && !Css.StyleOf(text).Has("-fx-underline"))
            text.ClearValue(TextBlock.TextDecorationsProperty);
        if (style["-fx-text-alignment"] is { } align)
            text.TextAlignment = align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
        if (CssValues.Size(style["-fx-line-spacing"]) is { } spacing)
        {
            text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            text.LineHeight = Math.Max(1, text.FontSize * 1.25 + spacing);
        }
    }
}

/// <summary>
/// JavaFX Button. 누르면 Click. DefaultButton 이면 창에서 Enter 로, CancelButton 이면 Esc 로 눌린다 (FxStage 가 본다).
/// 포커스가 있으면 Space · Enter 로도 눌린다.
/// </summary>
public class FxButton : FxLabel
{
    public event Action? Click;

    public bool IsDefault { get; set; }
    public bool IsCancel { get; set; }

    public FxButton(string text = "", params string[] classes) : base(text, new[] { "button" }.Concat(classes).ToArray())
    {
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        Alignment = Pos.Center;
        // CSS 가 아무것도 안 정했을 때의 JavaFX 기본 단추 모양 (modena 비슷하게)
        Background = new SolidColorBrush(Color.FromRgb(0xf4, 0xf4, 0xf4));
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xb5, 0xb5, 0xb5));
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(3);
        Padding = new Thickness(8, 4, 8, 4);
    }

    public void Fire()
    {
        if (IsEnabled)
            Click?.Invoke();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled)
            return;
        e.Handled = true;
        CaptureMouse();
        Css.SetPseudo(this, "pressed", true);
        Css.SetPseudo(this, "armed", true);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var wasPressed = Css.GetPseudo(this, "pressed");
        ReleaseMouseCapture();
        Css.SetPseudo(this, "pressed", false);
        Css.SetPseudo(this, "armed", false);
        if (!wasPressed)
            return;
        e.Handled = true;
        var p = e.GetPosition(this);
        if (p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight)
            Fire();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Space or Key.Enter && IsKeyboardFocused)
        {
            e.Handled = true;
            Fire();
        }
    }
}

/// <summary>JavaFX CheckBox — 네모 칸 + 글자. 체크하면 :selected</summary>
public class FxCheckBox : FxLabel
{
    private readonly Border box = new() { Width = 16, Height = 16, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1) };
    private readonly System.Windows.Shapes.Path mark = new()
    {
        Data = Geometry.Parse("M 3,8 L 6.5,11.5 L 13,4.5"),
        StrokeThickness = 2,
        Stroke = Brushes.White,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        Visibility = Visibility.Hidden,
    };
    private bool selected;

    public event Action<bool>? Changed;

    public FxCheckBox(string text = "", params string[] classes) : base(text, new[] { "check-box" }.Concat(classes).ToArray())
    {
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        box.Child = mark;
        Graphic = box;
        GraphicTextGap = 6;
        Refresh();
    }

    public bool IsSelected
    {
        get => selected;
        set
        {
            if (selected == value)
                return;
            selected = value;
            Css.SetPseudo(this, "selected", value);
            Refresh();
            Changed?.Invoke(value);
        }
    }

    private void Refresh()
    {
        var accent = CssValues.ColorOf(StyleSheets.Swap("#ff69a0")) ?? Colors.HotPink;
        box.Background = selected ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromArgb(0xb3, 0xff, 0xff, 0xff));
        box.BorderBrush = new SolidColorBrush(Color.FromArgb(0xcc, accent.R, accent.G, accent.B));
        mark.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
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
        IsSelected = !IsSelected;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Space)
        {
            e.Handled = true;
            IsSelected = !IsSelected;
        }
    }
}
