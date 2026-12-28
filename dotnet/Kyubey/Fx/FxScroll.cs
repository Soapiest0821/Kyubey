using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>
/// JavaFX ScrollPane. 바탕 · 테두리는 CSS 가 판에, 안쪽(.viewport) 바탕은 따로 칠한다 (.md-view &gt; .viewport 같은 규칙).
/// 스크롤바는 앱 전체에 한 벌 — style.css 의 .scroll-bar 처럼 얇은 테마색 막대 (6px, 화살표 없음).
/// </summary>
public class FxScroll : ScrollViewer, ICssTarget
{
    public static readonly DependencyProperty ViewportBackgroundProperty = DependencyProperty.Register(
        nameof(ViewportBackground), typeof(Brush), typeof(FxScroll), new PropertyMetadata(Brushes.Transparent));

    public static readonly DependencyProperty ViewportRadiusProperty = DependencyProperty.Register(
        nameof(ViewportRadius), typeof(CornerRadius), typeof(FxScroll), new PropertyMetadata(new CornerRadius()));

    private static ControlTemplate? template;

    public FxScroll(UIElement? content = null, params string[] classes)
    {
        Template = TemplateOnce();
        Content = content;
        Focusable = false;
        Background = Brushes.Transparent;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Css.Add(this, new[] { "scroll-pane" }.Concat(classes).ToArray());
    }

    public Brush ViewportBackground
    {
        get => (Brush)GetValue(ViewportBackgroundProperty);
        set => SetValue(ViewportBackgroundProperty, value);
    }

    public CornerRadius ViewportRadius
    {
        get => (CornerRadius)GetValue(ViewportRadiusProperty);
        set => SetValue(ViewportRadiusProperty, value);
    }

    /// <summary>setFitToWidth(true) — 가로는 판 너비에 맞추고 세로로만 굴린다</summary>
    public bool FitToWidth
    {
        set => HorizontalScrollBarVisibility = value ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    /// <summary>setVvalue(1) — 맨 밑으로</summary>
    public void ToBottom() => ScrollToEnd();

    public void ApplyCss(CssStyle style)
    {
        var viewport = Css.Resolve(this, "viewport");
        ViewportBackground = CssValues.Paint(viewport["-fx-background-color"] ?? viewport["-fx-background"]) ?? Brushes.Transparent;
        ViewportRadius = CssValues.Radii(viewport["-fx-background-radius"]) ?? new CornerRadius();
    }

    private static ControlTemplate TemplateOnce()
    {
        if (template != null)
            return template;
        template = (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                             xmlns:fx="clr-namespace:Kyubey.Fx.Styling;assembly=Kyubey"
                             xmlns:k="clr-namespace:Kyubey.Fx;assembly=Kyubey"
                             TargetType="{x:Type k:FxScroll}">
                <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                        BorderThickness="{TemplateBinding BorderThickness}" Padding="{TemplateBinding Padding}"
                        CornerRadius="{Binding Path=(fx:Css.CornerRadius), RelativeSource={RelativeSource TemplatedParent}}">
                    <Border Background="{TemplateBinding ViewportBackground}" CornerRadius="{TemplateBinding ViewportRadius}">
                        <Grid>
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="*" />
                                <ColumnDefinition Width="Auto" />
                            </Grid.ColumnDefinitions>
                            <Grid.RowDefinitions>
                                <RowDefinition Height="*" />
                                <RowDefinition Height="Auto" />
                            </Grid.RowDefinitions>
                            <ScrollContentPresenter x:Name="PART_ScrollContentPresenter" CanContentScroll="{TemplateBinding CanContentScroll}" />
                            <ScrollBar x:Name="PART_VerticalScrollBar" Grid.Column="1" Orientation="Vertical"
                                       Value="{TemplateBinding VerticalOffset}" Maximum="{TemplateBinding ScrollableHeight}"
                                       ViewportSize="{TemplateBinding ViewportHeight}"
                                       Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}" />
                            <ScrollBar x:Name="PART_HorizontalScrollBar" Grid.Row="1" Orientation="Horizontal"
                                       Value="{TemplateBinding HorizontalOffset}" Maximum="{TemplateBinding ScrollableWidth}"
                                       ViewportSize="{TemplateBinding ViewportWidth}"
                                       Visibility="{TemplateBinding ComputedHorizontalScrollBarVisibility}" />
                        </Grid>
                    </Border>
                </Border>
            </ControlTemplate>
            """);
        return template;
    }

    /// <summary>앱 전체 스크롤바 모양을 건다 (App 리소스). 색은 테마를 따르게 리소스 키 "ScrollThumb" 로</summary>
    public static void InstallScrollBarStyle(ResourceDictionary resources)
    {
        const string xaml = """
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                   xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollBar">
                <Setter Property="Background" Value="Transparent" />
                <Setter Property="MinWidth" Value="0" />
                <Setter Property="MinHeight" Value="0" />
                <Style.Triggers>
                    <Trigger Property="Orientation" Value="Vertical">
                        <Setter Property="Width" Value="6" />
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="ScrollBar">
                                    <Track x:Name="PART_Track" IsDirectionReversed="True">
                                        <Track.Thumb>
                                            <Thumb>
                                                <Thumb.Template>
                                                    <ControlTemplate TargetType="Thumb">
                                                        <Border CornerRadius="3" Background="{DynamicResource ScrollThumb}" />
                                                    </ControlTemplate>
                                                </Thumb.Template>
                                            </Thumb>
                                        </Track.Thumb>
                                    </Track>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Trigger>
                    <Trigger Property="Orientation" Value="Horizontal">
                        <Setter Property="Height" Value="6" />
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="ScrollBar">
                                    <Track x:Name="PART_Track">
                                        <Track.Thumb>
                                            <Thumb>
                                                <Thumb.Template>
                                                    <ControlTemplate TargetType="Thumb">
                                                        <Border CornerRadius="3" Background="{DynamicResource ScrollThumb}" />
                                                    </ControlTemplate>
                                                </Thumb.Template>
                                            </Thumb>
                                        </Track.Thumb>
                                    </Track>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Trigger>
                </Style.Triggers>
            </Style>
            """;
        resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = XamlReader.Parse(xaml);
        RefreshColors(resources);
    }

    public static void RefreshColors(ResourceDictionary resources)
    {
        resources["ScrollThumb"] = CssValues.Paint(StyleSheets.Swap("rgba(255, 105, 160, 0.45)")) ?? Brushes.HotPink;
    }
}
