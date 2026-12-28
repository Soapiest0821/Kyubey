using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>
/// JavaFX ColorPicker — 색 칸 단추. 누르면 색판(기본 색들 + #rrggbb 칸)이 뜬다.
/// 고르는 걸 막아 둘 땐 MouseTransparent 처럼 <see cref="Locked"/> 를 켠다 (흐려지지 않게).
/// </summary>
public sealed class FxColorPicker : FxButton
{
    private readonly Border swatch = new() { Width = 22, Height = 14, CornerRadius = new CornerRadius(2), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)) };
    private Color value;

    public event Action<Color>? Changed;

    /// <summary>눌러도 안 열리게 (setMouseTransparent)</summary>
    public bool Locked { get; set; }

    private static readonly string[] palette =
    {
        "#ffffff", "#d9d9d9", "#a6a6a6", "#7f7f7f", "#4d4d4d", "#000000",
        "#ffcccc", "#ff9999", "#ff6666", "#ff3333", "#e60000", "#990000",
        "#ffe0cc", "#ffc299", "#ffa366", "#ff8533", "#e65c00", "#993d00",
        "#fff5cc", "#ffeb99", "#ffe066", "#ffd633", "#e6b800", "#997a00",
        "#e0f5cc", "#c2eb99", "#a3e066", "#85d633", "#5cb800", "#3d7a00",
        "#ccf5f0", "#99ebe0", "#66e0d1", "#33d6c2", "#00b8a3", "#007a6b",
        "#cce0ff", "#99c2ff", "#66a3ff", "#3385ff", "#0062e6", "#004199",
        "#e0ccff", "#c299ff", "#a366ff", "#8533ff", "#5c00e6", "#3d0099",
        "#ffccf0", "#ff99e0", "#ff66d1", "#ff33c2", "#e600a3", "#99006b",
        "#ff69a0", "#ff9cc2", "#e05a8a", "#c86bd6", "#ffb36b", "#f27a8f",
        "#7cc33f", "#f5b915", "#5aa9e6", "#a07be0", "#ff8a4c", "#4b505a",
    };

    public FxColorPicker(Color initial) : base("", "color-picker")
    {
        Graphic = swatch;
        GraphicOnly = true;
        Value = initial;
        Click += Open;
    }

    public Color Value
    {
        get => value;
        set
        {
            this.value = value;
            swatch.Background = new SolidColorBrush(value);
        }
    }

    private void Open()
    {
        if (Locked)
            return;
        var grid = new UniformGrid { Columns = 6 };
        FxPopup? popup = null;
        foreach (var hex in palette)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var cell = new Border
            {
                Width = 18, Height = 18, Margin = new Thickness(1.5),
                Background = new SolidColorBrush(c),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
            };
            cell.MouseLeftButtonUp += (_, _) => Pick(c);
            grid.Children.Add(cell);
        }
        var field = new FxTextField(Hex(value)) { Width = 90, Margin = new Thickness(0, 6, 0, 0) };
        field.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            if (CssValues.ColorOf(field.Text.Trim()) is { } c)
                Pick(Color.FromRgb(c.R, c.G, c.B));
        };
        var box = new FxVBox(0, grid, field)
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xb5, 0xb5, 0xb5)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(4),
        };
        popup = new FxPopup(box);
        var at = PointToScreen(new Point(0, ActualHeight));
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
            at = source.CompositionTarget.TransformFromDevice.Transform(at);
        popup.Show(this, at.X, at.Y + 2);

        void Pick(Color c)
        {
            Value = c;
            popup?.Hide();
            Changed?.Invoke(c);
        }
    }

    /// <summary>#rrggbb</summary>
    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
}

/// <summary>JavaFX Slider — 가는 막대 위 둥근 손잡이, 눈금. 눈금에 붙일 수 있다</summary>
public sealed class FxSlider : Slider
{
    private static ControlTemplate? template;

    public FxSlider(double min, double max, double value)
    {
        Minimum = min;
        Maximum = max;
        Value = value;
        Focusable = true;
        FocusVisualStyle = null;
        Template = TemplateOnce();
        Css.Add(this, "slider");
    }

    private static ControlTemplate TemplateOnce()
    {
        if (template != null)
            return template;
        template = (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Slider">
                <Grid MinHeight="26" Background="Transparent">
                    <Grid.RowDefinitions>
                        <RowDefinition Height="*" />
                        <RowDefinition Height="Auto" />
                    </Grid.RowDefinitions>
                    <Border Height="5" CornerRadius="2.5" VerticalAlignment="Center" Margin="7,0"
                            Background="#FFD4D4D4" BorderBrush="#FFB5B5B5" BorderThickness="1" />
                    <Track x:Name="PART_Track">
                        <Track.DecreaseRepeatButton>
                            <RepeatButton Command="Slider.DecreaseLarge" Opacity="0" Focusable="False" />
                        </Track.DecreaseRepeatButton>
                        <Track.IncreaseRepeatButton>
                            <RepeatButton Command="Slider.IncreaseLarge" Opacity="0" Focusable="False" />
                        </Track.IncreaseRepeatButton>
                        <Track.Thumb>
                            <Thumb Width="14" Height="14">
                                <Thumb.Template>
                                    <ControlTemplate TargetType="Thumb">
                                        <Ellipse Fill="#FFFAFAFA" Stroke="#FF9A9A9A" StrokeThickness="1" />
                                    </ControlTemplate>
                                </Thumb.Template>
                            </Thumb>
                        </Track.Thumb>
                    </Track>
                    <TickBar Grid.Row="1" Fill="#FF9A9A9A" Height="4" Margin="7,1,7,0" Placement="Bottom" />
                </Grid>
            </ControlTemplate>
            """);
        return template;
    }
}
