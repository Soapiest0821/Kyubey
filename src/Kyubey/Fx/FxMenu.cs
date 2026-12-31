using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>
/// JavaFX ContextMenu — 오른쪽 클릭 메뉴. style.css 의 .context-menu &gt; .menu-item &gt; .label 구조를 그대로 따른다.
/// 띄운 창의 시트를 물려받는다 (Java 판도 그렇다).
/// </summary>
public class FxContextMenu
{
    /// <summary>그림자가 번질 자리. 팝업 창은 속 크기에 딱 맞아서, 안 비워두면 그림자가 네모나게 잘린다</summary>
    private const double ShadowRoom = 14;

    private readonly Popup popup;
    private readonly Border root;
    private readonly FxVBox list = new();
    private FxContextMenu? parentMenu;
    private FxContextMenu? openSub;

    public List<FxMenuEntry> Items { get; } = new();

    public event Action? Showing;
    public event Action? Hidden;

    public FxContextMenu(params FxMenuEntry[] items)
    {
        root = Css.Add(new Border(), "context-menu");
        root.Child = list;
        root.Focusable = true;
        root.FocusVisualStyle = null;
        root.Margin = new Thickness(ShadowRoom);
        // CSS 가 없을 때 기본 모양
        root.Background = Brushes.White;
        popup = new Popup
        {
            Child = root,
            AllowsTransparency = true,
            StaysOpen = false,
            Placement = PlacementMode.Absolute,
            PopupAnimation = PopupAnimation.None,
        };
        popup.Closed += (_, _) =>
        {
            openSub?.Hide();
            Hidden?.Invoke();
        };
        root.PreviewKeyDown += OnKey;
        Items.AddRange(items);
    }

    /// <summary>getStyleClass().add — 메뉴마다 따로 꾸밀 때 (chat-menu …)</summary>
    public void AddClass(params string[] classes) => Css.Add(root, classes);

    public bool IsShowing => popup.IsOpen;

    /// <summary>화면 좌표(장치 독립 픽셀)에 띄운다. owner 는 시트 · 글꼴을 물려줄 요소</summary>
    public void Show(FrameworkElement owner, Point screen) => Open(owner, PlacementMode.Absolute, screen.X, screen.Y);

    /// <summary>요소 바로 위(왼쪽 맞춤)에 — 화면 아래쪽 단추용</summary>
    public void ShowAbove(FrameworkElement anchor) => Open(anchor, PlacementMode.Top, 0, -4);

    private void Open(FrameworkElement owner, PlacementMode placement, double x, double y)
    {
        Build();
        var window = Window.GetWindow(owner);
        Css.SetSheet(root, window != null ? Css.GetSheet(window) : StyleSheets.Dialog);
        root.SetValue(TextElement.FontFamilyProperty, owner.GetValue(TextElement.FontFamilyProperty));
        popup.PlacementTarget = owner;
        popup.Placement = placement;
        popup.HorizontalOffset = x;
        popup.VerticalOffset = y;
        Showing?.Invoke();
        popup.IsOpen = true;
        Css.RestyleTree(root);
        root.Dispatcher.BeginInvoke(() => root.Focus());
    }

    /// <summary>마우스가 있는 자리에 (오른쪽 클릭)</summary>
    public void ShowAtMouse(FrameworkElement owner)
    {
        var p = owner.PointToScreen(Mouse.GetPosition(owner));
        Show(owner, ToDip(owner, p));
    }

    /// <summary>요소 바로 밑(왼쪽 맞춤)에</summary>
    public void ShowBelow(FrameworkElement anchor, double dx = 0, double dy = 0)
    {
        var p = anchor.PointToScreen(new Point(dx, anchor.ActualHeight + dy));
        Show(anchor, ToDip(anchor, p));
    }

    private static Point ToDip(Visual v, Point device)
    {
        var source = PresentationSource.FromVisual(v);
        return source?.CompositionTarget != null ? source.CompositionTarget.TransformFromDevice.Transform(device) : device;
    }

    public void Hide()
    {
        openSub?.Hide();
        popup.IsOpen = false;
    }

    /// <summary>메뉴째 다 닫는다 (하위 메뉴에서 골랐을 때)</summary>
    internal void HideAll()
    {
        var top = this;
        while (top.parentMenu != null)
            top = top.parentMenu;
        top.Hide();
    }

    private void Build()
    {
        list.Children.Clear();
        foreach (var item in Items)
        {
            if (!item.Visible)
                continue;
            item.Owner = this;
            var view = item.View();
            if (view.Parent is Panel old)
                old.Children.Remove(view);
            list.Children.Add(view);
        }
    }

    internal void OpenSub(FxMenu menu, FrameworkElement row)
    {
        if (openSub != null && openSub != menu.Sub)
            openSub.Hide();
        openSub = menu.Sub;
        menu.Sub.parentMenu = this;
        var p = row.PointToScreen(new Point(row.ActualWidth, 0));
        menu.Sub.Show(row, ToDip(row, p));
        menu.Sub.popup.StaysOpen = true;
    }

    internal void CloseSub()
    {
        openSub?.Hide();
        openSub = null;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var rows = list.Children.OfType<FrameworkElement>().Where(r => r.IsEnabled && !Css.Has(r, "separator-menu-item")).ToList();
        if (rows.Count == 0)
            return;
        var at = rows.FindIndex(r => Css.GetPseudo(r, "focused"));
        switch (e.Key)
        {
            case Key.Down:
                Focus(rows, at < 0 ? 0 : (at + 1) % rows.Count);
                e.Handled = true;
                break;
            case Key.Up:
                Focus(rows, at <= 0 ? rows.Count - 1 : at - 1);
                e.Handled = true;
                break;
            case Key.Enter:
            case Key.Space:
                if (at >= 0 && rows[at].Tag is FxMenuEntry entry)
                    entry.Activate();
                e.Handled = true;
                break;
            case Key.Escape:
                Hide();
                e.Handled = true;
                break;
            case Key.Left when parentMenu != null:
                Hide();
                e.Handled = true;
                break;
        }
    }

    private static void Focus(List<FrameworkElement> rows, int index)
    {
        for (var i = 0; i < rows.Count; i++)
            Css.SetPseudo(rows[i], "focused", i == index);
    }
}

/// <summary>메뉴 줄 하나 (MenuItem · Separator · Menu …)</summary>
public abstract class FxMenuEntry
{
    public bool Visible { get; set; } = true;
    public bool Disabled { get; set; }
    internal FxContextMenu? Owner { get; set; }
    public List<string> Classes { get; } = new();

    internal abstract FrameworkElement View();

    internal virtual void Activate()
    {
    }
}

/// <summary>JavaFX MenuItem — 글자, 앞 그림(Graphic), 오른쪽 단축키 글자(Accelerator)</summary>
public class FxMenuItem : FxMenuEntry
{
    public string Text { get; set; }
    public string? Accelerator { get; set; }
    public UIElement? Graphic { get; set; }
    public Action? OnAction { get; set; }
    /// <summary>글자를 그때그때 정할 때 (펴졌는지 따라 바뀌는 이름 같은 것)</summary>
    public Func<string>? TextFunc { get; set; }

    public FxMenuItem(string text = "", Action? onAction = null)
    {
        Text = text;
        OnAction = onAction;
    }

    internal override FrameworkElement View()
    {
        var row = new Border { Tag = this, Background = Brushes.Transparent };
        var grid = new DockPanel { LastChildFill = true };
        if (Accelerator != null)
        {
            var acc = new FxLabel(Accelerator, "accelerator-text") { Margin = new Thickness(18, 0, 0, 0) };
            DockPanel.SetDock(acc, Dock.Right);
            grid.Children.Add(acc);
        }
        if (Graphic != null)
        {
            if (Graphic is FrameworkElement g)
            {
                if (g.Parent is Panel p)
                    p.Children.Remove(g);
                else if (g.Parent is Decorator d)
                    d.Child = null;
                g.Margin = new Thickness(0, 0, 6, 0);
                g.VerticalAlignment = VerticalAlignment.Center;
            }
            DockPanel.SetDock(Graphic, Dock.Left);
            grid.Children.Add(Graphic);
        }
        ExtraRight(grid);
        grid.Children.Add(new FxLabel(TextFunc?.Invoke() ?? Text));
        row.Child = grid;
        Css.Add(row, new[] { "menu-item" }.Concat(Classes).ToArray());
        row.IsEnabled = !Disabled;
        row.MouseEnter += (_, _) =>
        {
            Owner?.CloseSub();
            Hovered(row);
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Activate();
        };
        return row;
    }

    protected virtual void ExtraRight(DockPanel grid)
    {
    }

    protected virtual void Hovered(FrameworkElement row)
    {
    }

    internal override void Activate()
    {
        if (Disabled)
            return;
        Owner?.HideAll();
        OnAction?.Invoke();
    }
}

/// <summary>JavaFX RadioMenuItem — 고르면 앞에 점(✔). 같은 무리(Group)에선 하나만</summary>
public class FxRadioMenuItem : FxMenuItem
{
    public bool Selected { get; set; }
    public List<FxRadioMenuItem>? Group { get; set; }

    public FxRadioMenuItem(string text = "", Action? onAction = null) : base(text, onAction) { }

    internal override FrameworkElement View()
    {
        Graphic = new TextBlock { Text = Selected ? "●" : "", Width = 12, FontSize = 9, VerticalAlignment = VerticalAlignment.Center };
        return base.View();
    }

    internal override void Activate()
    {
        if (Group != null)
        {
            foreach (var other in Group)
                other.Selected = false;
        }
        Selected = true;
        base.Activate();
    }
}

/// <summary>JavaFX SeparatorMenuItem — 가는 줄</summary>
public sealed class FxSeparatorMenuItem : FxMenuEntry
{
    internal override FrameworkElement View()
    {
        var line = Css.Add(new Border { Height = 1, BorderThickness = new Thickness(0, 1, 0, 0) }, "line");
        var row = Css.Add(new Border { Child = line }, "separator-menu-item");
        row.IsEnabled = false;
        return row;
    }
}

/// <summary>JavaFX Menu — 마우스를 올리면 옆으로 하위 메뉴가 펴진다</summary>
public sealed class FxMenu : FxMenuItem
{
    public FxContextMenu Sub { get; } = new();

    public FxMenu(string text, params FxMenuEntry[] items) : base(text)
    {
        Sub.Items.AddRange(items);
        Classes.Add("menu");
    }

    internal override FrameworkElement View()
    {
        var row = base.View();
        Css.Remove(row, "menu-item");
        Sub.Showing += () => Css.SetPseudo(row, "showing", true);
        Sub.Hidden += () => Css.SetPseudo(row, "showing", false);
        return row;
    }

    protected override void ExtraRight(DockPanel grid)
    {
        var arrow = Css.Add(new Border
        {
            Width = 6,
            Height = 8,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Gray,
            Clip = Geometry.Parse("M0,0 L6,4 L0,8 Z"),
        }, "arrow");
        var container = Css.Add(new Border { Child = arrow }, "right-container");
        DockPanel.SetDock(container, Dock.Right);
        grid.Children.Add(container);
    }

    protected override void Hovered(FrameworkElement row) => Owner?.OpenSub(this, row);

    internal override void Activate()
    {
    }
}

/// <summary>JavaFX CustomMenuItem — 아무 모양이나 메뉴 한 줄로 (수다 반응 줄 같은 것)</summary>
public sealed class FxCustomMenuItem : FxMenuEntry
{
    private readonly FrameworkElement content;
    public bool HideOnClick { get; set; } = true;

    public FxCustomMenuItem(FrameworkElement content) => this.content = content;

    internal override FrameworkElement View()
    {
        if (content.Parent is Decorator d)
            d.Child = null;
        var row = new Border { Child = content, Tag = this };
        Css.Add(row, new[] { "menu-item" }.Concat(Classes).ToArray());
        return row;
    }

    internal override void Activate()
    {
        if (HideOnClick)
            Owner?.HideAll();
    }
}
