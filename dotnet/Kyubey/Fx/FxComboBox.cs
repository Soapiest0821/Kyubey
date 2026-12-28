using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>
/// JavaFX ComboBox — 고른 걸 보여주는 칸(ButtonCell) + 오른쪽 화살표. 누르면 밑으로 목록이 펴진다.
/// 펼친 목록은 콤보의 자식으로 쳐서 (.goal-picker .list-cell 같은 규칙이 먹게) 칠한다.
/// 못 고르는 줄(그 줄 IsEnabled 가 꺼진 것)은 눌러도 안 골라진다.
/// </summary>
public sealed class FxComboBox<T> : Border where T : class
{
    private readonly FxListCell buttonCell = new();
    private readonly FxListView<T> list = new("combo-box-popup");
    private readonly FxPopup popup;
    private T? value;

    /// <summary>펼친 목록 한 줄 (updateItem)</summary>
    public Action<FxListCell, T>? CellFactory
    {
        get => list.CellFactory;
        set => list.CellFactory = value;
    }

    /// <summary>고른 걸 보여주는 칸 (setButtonCell). item 이 null 이면 아무것도 안 고른 것</summary>
    public Action<FxListCell, T?>? ButtonCellFactory { get; set; }

    public string PromptText { get; set; } = "";

    public event Action<T?>? ValueChanged;

    public FxComboBox(params string[] classes)
    {
        Css.Add(this, new[] { "combo-box-base", "combo-box" }.Concat(classes).ToArray());
        Background = Brushes.White;
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xb5, 0xb5, 0xb5));
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(3);
        Cursor = Cursors.Hand;
        Css.SetPseudo(buttonCell, "filled", false);
        buttonCell.Background = Brushes.Transparent;
        var arrow = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L7,0 L3.5,4 Z"),
            Fill = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
            Margin = new Thickness(4, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(arrow, Dock.Right);
        row.Children.Add(arrow);
        row.Children.Add(buttonCell);
        Child = row;

        list.MaxHeight = 260;
        popup = new FxPopup(list);
        Css.SetParent(list, this);
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var cell = Visuals.Ancestor<FxListCell>(e.OriginalSource as DependencyObject);
            if (cell?.ItemObject is T item && cell.IsEnabled)
            {
                popup.Hide();
                Pick(item);
            }
            e.Handled = true;
        };
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (popup.IsShowing)
            {
                popup.Hide();
                return;
            }
            Open();
        };
        RefreshButton();
    }

    public IList<T> Items => list.Items;

    public void SetItems(IEnumerable<T> items) => list.SetAll(items);

    public T? Value
    {
        get => value;
        set
        {
            this.value = value;
            RefreshButton();
        }
    }

    private void Pick(T item)
    {
        if (ReferenceEquals(item, value))
            return;
        value = item;
        RefreshButton();
        ValueChanged?.Invoke(item);
    }

    private void Open()
    {
        list.MinWidth = ActualWidth;
        list.SelectedItem = value;
        var at = PointToScreen(new Point(0, ActualHeight));
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
            at = source.CompositionTarget.TransformFromDevice.Transform(at);
        popup.Show(this, at.X, at.Y + 1);
        if (value != null)
            list.ScrollIntoView(value);
    }

    private void RefreshButton()
    {
        buttonCell.Graphic = null;
        buttonCell.Text = "";
        if (ButtonCellFactory != null)
            ButtonCellFactory(buttonCell, value);
        else
            buttonCell.Text = value?.ToString() ?? PromptText;
        if (value == null && ButtonCellFactory == null)
            buttonCell.Text = PromptText;
    }
}
