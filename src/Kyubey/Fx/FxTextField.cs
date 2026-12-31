using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>
/// JavaFX TextField / TextArea. 모양(바탕 · 테두리 · 둥근 모서리 · 여백 · 글자색)은 CSS 가 정한다.
/// 비어 있을 때 흐린 안내(PromptText)를 띄운다. 한글은 WPF 가 알아서 조합해 보여준다.
/// </summary>
public class FxTextField : TextBox, ICssTarget
{
    public static readonly DependencyProperty PromptTextProperty = DependencyProperty.Register(
        nameof(PromptText), typeof(string), typeof(FxTextField), new PropertyMetadata(""));

    public static readonly DependencyProperty IsEmptyProperty = DependencyProperty.Register(
        nameof(IsEmpty), typeof(bool), typeof(FxTextField), new PropertyMetadata(true));

    public static readonly DependencyProperty PromptBrushProperty = DependencyProperty.Register(
        nameof(PromptBrush), typeof(Brush), typeof(FxTextField), new PropertyMetadata(new SolidColorBrush(Color.FromArgb(0x80, 0x33, 0x33, 0x33))));

    private static ControlTemplate? template;

    public FxTextField(string text = "", params string[] classes)
    {
        Template = TemplateOnce();
        Text = text;
        FocusVisualStyle = null;
        // CSS 가 아무것도 안 정했을 때의 JavaFX 기본 입력칸 (modena 비슷하게)
        Background = Brushes.White;
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xb5, 0xb5, 0xb5));
        BorderThickness = new Thickness(1);
        Padding = new Thickness(7, 4, 7, 4);
        Css.SetCornerRadius(this, new CornerRadius(3));
        VerticalContentAlignment = VerticalAlignment.Center;
        TextChanged += (_, _) => IsEmpty = Text.Length == 0;
        IsEmpty = Text.Length == 0;
        // 오른쪽 클릭 메뉴도 위젯 옷을 입힌다 (JavaFX 기본 입력칸 메뉴와 같은 항목)
        ContextMenu = null;
        MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Focus();
            (Menu ?? DefaultMenu()).ShowAtMouse(this);
        };
        Css.Add(this, new[] { "text-input", Multiline ? "text-area" : "text-field" }.Concat(classes).ToArray());
    }

    protected virtual bool Multiline => false;

    public string PromptText
    {
        get => (string)GetValue(PromptTextProperty);
        set => SetValue(PromptTextProperty, value ?? "");
    }

    public bool IsEmpty
    {
        get => (bool)GetValue(IsEmptyProperty);
        private set => SetValue(IsEmptyProperty, value);
    }

    public Brush PromptBrush
    {
        get => (Brush)GetValue(PromptBrushProperty);
        set => SetValue(PromptBrushProperty, value);
    }

    /// <summary>오른쪽 클릭 메뉴를 갈아 끼운다 (setContextMenu). null 이면 기본 메뉴</summary>
    public FxContextMenu? Menu { get; set; }

    /// <summary>JavaFX 기본 입력칸 메뉴 — 실행 취소 · 다시 실행 · 잘라내기 · 복사 · 붙여넣기 · 삭제 · 모두 선택</summary>
    private FxContextMenu DefaultMenu()
    {
        var picked = SelectionLength > 0;
        var menu = new FxContextMenu(
            new FxMenuItem("실행 취소", () => Undo()) { Disabled = !CanUndo || IsReadOnly },
            new FxMenuItem("다시 실행", () => Redo()) { Disabled = !CanRedo || IsReadOnly },
            new FxMenuItem("잘라내기", Cut) { Disabled = !picked || IsReadOnly },
            new FxMenuItem("복사", Copy) { Disabled = !picked },
            new FxMenuItem("붙여넣기", Paste) { Disabled = IsReadOnly || !Clipboard.ContainsText() },
            new FxMenuItem("삭제", () => SelectedText = "") { Disabled = !picked || IsReadOnly },
            new FxSeparatorMenuItem(),
            new FxMenuItem("모두 선택", SelectAll) { Disabled = Text.Length == 0 });
        return menu;
    }

    /// <summary>캐럿을 끝으로 (positionCaret(getLength()))</summary>
    public void End() => CaretIndex = Text.Length;

    public virtual void ApplyCss(CssStyle style)
    {
        // 안내 글씨는 글자색을 흐리게 (JavaFX 의 -fx-prompt-text-fill 기본값과 비슷하게)
        if (Foreground is SolidColorBrush fg)
            PromptBrush = new SolidColorBrush(Color.FromArgb((byte)(fg.Color.A * 0.5), fg.Color.R, fg.Color.G, fg.Color.B));
        if (CssValues.Paint(style["-fx-highlight-fill"]) is SolidColorBrush hl)
            SelectionBrush = hl;
        CaretBrush = Foreground;
    }

    private static ControlTemplate TemplateOnce()
    {
        if (template != null)
            return template;
        // 여백(Padding)은 WPF 가 PART_ContentHost 에 알아서 넣는다 — 바깥 Grid 에 또 주면 두 번 먹는다.
        // 여러 줄 칸만 한 겹 더 둔다 (JavaFX TextArea 는 .content 안쪽 여백이 따로 있다)
        const string xaml = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                             xmlns:fx="clr-namespace:Kyubey.Fx.Styling;assembly=Kyubey"
                             xmlns:k="clr-namespace:Kyubey.Fx;assembly=Kyubey"
                             TargetType="{x:Type k:FxTextField}">
                <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                        BorderThickness="{TemplateBinding BorderThickness}"
                        CornerRadius="{Binding Path=(fx:Css.CornerRadius), RelativeSource={RelativeSource TemplatedParent}}"
                        Effect="{TemplateBinding Effect}" SnapsToDevicePixels="True">
                    <Grid x:Name="Inner">
                        <TextBlock x:Name="Prompt" Text="{TemplateBinding PromptText}" Foreground="{TemplateBinding PromptBrush}"
                                   VerticalAlignment="{TemplateBinding VerticalContentAlignment}" Margin="{TemplateBinding Padding}" Padding="2,0,0,0"
                                   TextWrapping="{TemplateBinding TextWrapping}" IsHitTestVisible="False" Visibility="Collapsed" />
                        <ScrollViewer x:Name="PART_ContentHost" Focusable="False"
                                      VerticalAlignment="{TemplateBinding VerticalContentAlignment}"
                                      HorizontalScrollBarVisibility="{TemplateBinding HorizontalScrollBarVisibility}"
                                      VerticalScrollBarVisibility="{TemplateBinding VerticalScrollBarVisibility}" />
                    </Grid>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property="AcceptsReturn" Value="True">
                        <Setter TargetName="Inner" Property="Margin" Value="{Binding Padding, RelativeSource={RelativeSource TemplatedParent}}" />
                    </Trigger>
                    <Trigger Property="IsEmpty" Value="True">
                        <Setter TargetName="Prompt" Property="Visibility" Value="Visible" />
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        template = (ControlTemplate)FxXaml.Parse(xaml);
        return template;
    }
}

/// <summary>JavaFX TextArea — 여러 줄, 줄바꿈</summary>
public class FxTextArea : FxTextField
{
    public FxTextArea(string text = "", params string[] classes) : base(text, classes)
    {
        AcceptsReturn = true;
        AcceptsTab = false;
        TextWrapping = TextWrapping.Wrap;
        VerticalContentAlignment = VerticalAlignment.Top;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
    }

    protected override bool Multiline => true;

    /// <summary>setPrefRowCount — 줄 수만큼 키를 잡는다</summary>
    public int PrefRowCount
    {
        set => MinHeight = value * (FontSize * 1.35) + Padding.Top + Padding.Bottom + 4;
    }

    /// <summary>Ctrl+Enter 같은 걸 칸이 먹기 전에 받으려고</summary>
    public event Action<KeyEventArgs>? KeyFilter;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        KeyFilter?.Invoke(e);
        if (!e.Handled)
            base.OnPreviewKeyDown(e);
    }
}
