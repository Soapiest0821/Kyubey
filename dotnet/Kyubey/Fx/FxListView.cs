using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>
/// JavaFX ListCell — 목록 한 줄. 클래스 list-cell, 상태 :filled :selected (:hover 는 마우스로).
/// 글자만 띄우면 Text, 따로 꾸미려면 Graphic.
/// </summary>
public class FxListCell : FxLabel
{
    public int Index { get; internal set; } = -1;
    public object? ItemObject { get; internal set; }

    public FxListCell() : base("", "list-cell")
    {
        Css.SetPseudo(this, "filled", true);
        WrapText = false;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Alignment = Pos.CenterLeft;
    }

    public bool Selected
    {
        get => Css.GetPseudo(this, "selected");
        set => Css.SetPseudo(this, "selected", value);
    }
}

/// <summary>
/// JavaFX ListView. 항목은 Items, 한 줄 모양은 CellFactory 가 (안 주면 ToString 글자).
/// 바탕 · 테두리는 CSS 의 .list-view 가 정한다.
/// </summary>
public class FxListView<T> : ListBox, ICssTarget
{
    /// <summary>(줄, 항목) — 줄을 꾸민다 (updateItem)</summary>
    public Action<FxListCell, T>? CellFactory { get; set; }

    public new ObservableCollection<T> Items { get; } = new();

    private double fixedCellSize = double.NaN;

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder), typeof(object), typeof(FxListView<T>), new PropertyMetadata(null));

    /// <summary>항목이 하나도 없을 때 가운데 띄울 것 (setPlaceholder)</summary>
    public object? Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set
        {
            SetValue(PlaceholderProperty, value is FrameworkElement el ? Css.Add(new Border { Child = el }, "placeholder") : value);
        }
    }

    private static ControlTemplate? listTemplate;
    private static Style? itemStyle;

    public FxListView(params string[] classes)
    {
        ItemsSource = Items;
        Template = ListTemplate();
        ItemContainerStyle = ItemStyle();
        FocusVisualStyle = null;
        Background = Brushes.White;
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xb5, 0xb5, 0xb5));
        BorderThickness = new Thickness(1);
        Padding = new Thickness(1);
        ScrollViewer.SetHorizontalScrollBarVisibility(this, System.Windows.Controls.ScrollBarVisibility.Disabled);
        ScrollViewer.SetCanContentScroll(this, false);
        VirtualizingPanel.SetIsVirtualizing(this, false);
        Css.Add(this, new[] { "list-view" }.Concat(classes).ToArray());
        SelectionChanged += (_, _) => SyncSelection();
    }

    /// <summary>setFixedCellSize</summary>
    public double FixedCellSize
    {
        get => fixedCellSize;
        set
        {
            fixedCellSize = value;
            foreach (var cell in Cells())
                cell.Height = value;
        }
    }

    public T? Selected => SelectedItem is T t ? t : default;

    public void SetAll(IEnumerable<T> items)
    {
        Items.Clear();
        foreach (var item in items)
            Items.Add(item);
    }

    /// <summary>그 줄을 고르고 보이게 굴린다</summary>
    public void Select(int index)
    {
        if (index < 0 || index >= Items.Count)
        {
            SelectedIndex = -1;
            return;
        }
        SelectedIndex = index;
    }

    public void ScrollTo(int index)
    {
        if (index >= 0 && index < Items.Count)
            ScrollIntoView(Items[index]);
    }

    /// <summary>지금 그려진 줄들</summary>
    public IEnumerable<FxListCell> Cells()
    {
        foreach (var item in Items)
        {
            if (ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container && container.Content is FxListCell cell)
                yield return cell;
        }
    }

    /// <summary>항목 하나가 바뀌었으면 그 줄을 다시 꾸민다 (refresh)</summary>
    public void Refresh()
    {
        var index = 0;
        foreach (var item in Items)
        {
            if (ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container && container.Content is FxListCell cell)
                Fill(cell, item, index);
            index++;
        }
    }

    protected override DependencyObject GetContainerForItemOverride() => new ListBoxItem();

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is not ListBoxItem container)
            return;
        var cell = new FxListCell();
        if (!double.IsNaN(fixedCellSize))
            cell.Height = fixedCellSize;
        container.Content = cell;
        container.DataContext = item;
        Fill(cell, (T)item, Items.IndexOf((T)item));
        cell.Selected = container.IsSelected;
    }

    private void Fill(FxListCell cell, T item, int index)
    {
        cell.Index = index;
        cell.ItemObject = item;
        cell.Graphic = null;
        cell.GraphicOnly = false;
        if (CellFactory != null)
            CellFactory(cell, item);
        else
            cell.Text = item?.ToString() ?? "";
    }

    private void SyncSelection()
    {
        foreach (var item in Items)
        {
            if (ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container && container.Content is FxListCell cell)
                cell.Selected = container.IsSelected;
        }
    }

    public virtual void ApplyCss(CssStyle style)
    {
    }

    private static ControlTemplate ListTemplate()
    {
        if (listTemplate != null)
            return listTemplate;
        const string xaml = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                             xmlns:fx="clr-namespace:Kyubey.Fx.Styling;assembly=Kyubey"
                             TargetType="ListBox">
                <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                        BorderThickness="{TemplateBinding BorderThickness}" Padding="{TemplateBinding Padding}"
                        CornerRadius="{Binding Path=(fx:Css.CornerRadius), RelativeSource={RelativeSource TemplatedParent}}"
                        SnapsToDevicePixels="True">
                    <Grid>
                        <ScrollViewer x:Name="Scroller" Focusable="False" Padding="0"
                                      HorizontalScrollBarVisibility="{TemplateBinding ScrollViewer.HorizontalScrollBarVisibility}"
                                      VerticalScrollBarVisibility="{TemplateBinding ScrollViewer.VerticalScrollBarVisibility}"
                                      CanContentScroll="{TemplateBinding ScrollViewer.CanContentScroll}">
                            <ItemsPresenter />
                        </ScrollViewer>
                        <ContentPresenter x:Name="Placeholder" Content="{Binding Placeholder, RelativeSource={RelativeSource TemplatedParent}}"
                                          HorizontalAlignment="Center" VerticalAlignment="Center" Visibility="Collapsed" IsHitTestVisible="False" />
                    </Grid>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property="HasItems" Value="False">
                        <Setter TargetName="Placeholder" Property="Visibility" Value="Visible" />
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        listTemplate = (ControlTemplate)XamlReader.Parse(xaml);
        return listTemplate;
    }

    private static Style ItemStyle()
    {
        if (itemStyle != null)
            return itemStyle;
        const string xaml = """
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ListBoxItem">
                <Setter Property="FocusVisualStyle" Value="{x:Null}" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" />
                <Setter Property="HorizontalContentAlignment" Value="Stretch" />
                <Setter Property="Padding" Value="0" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ListBoxItem">
                            <ContentPresenter HorizontalAlignment="Stretch" />
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>
            """;
        itemStyle = (Style)XamlReader.Parse(xaml);
        return itemStyle;
    }
}
