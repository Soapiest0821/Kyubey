using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Fx.Styling;

namespace Kyubey.Fx;

/// <summary>
/// JavaFX Stage(StageStyle.TRANSPARENT) + Scene. 위젯의 모든 창이 이걸 쓴다.
///
/// 타이틀바 없는 투명 창에 style.css 시트를 건다 (위젯 창은 투명도 배율까지 — <see cref="Widget"/>).
/// Enter 는 DefaultButton, Esc 는 CancelButton(없으면 <see cref="OnEscape"/>, 그것도 없으면 닫기).
/// </summary>
public class FxStage : Window
{
    /// <summary>위젯 창이면 투명도 배율이 든 시트를 쓴다</summary>
    public bool Widget { get; init; }

    /// <summary>Esc 를 눌렀을 때 (CancelButton 이 없으면). 안 주면 닫는다. false 면 Esc 를 안 먹는다</summary>
    public Func<bool>? OnEscape { get; set; }

    private static readonly List<FxStage> modals = new();

    /// <summary>지금 닫히기를 기다리는 맨 위 대화 상자. 떠 있는 동안 딴 창은 키도 포커스도 안 받는다</summary>
    public static FxStage? Modal => modals.LastOrDefault(m => m.IsVisible);

    private bool Blocked => Modal is { } modal && modal != this;

    public FxStage()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        // JavaFX 기본 글자 (윈도우 12px)
        FontSize = 12;
        Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));
        ApplySheet();
        KeyDown += OnKey;
        // 대화 상자 뒤 창이 키를 쥐고 있으면 Esc 에 그 창만 숨고 대화 상자가 덩그러니 남는다 — 대화 상자로 넘긴다
        PreviewKeyDown += (_, e) =>
        {
            if (!Blocked || Modal is not { } modal)
                return;
            e.Handled = true;
            modal.Activate();
            if (e.Key == Key.Escape)
                modal.PressEscape();
        };
        PreviewGotKeyboardFocus += (_, e) => e.Handled |= Blocked;
    }

    /// <summary>닫히면서 뒤 창으로 포커스가 돌아가니, 그 전에 막던 걸 푼다</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel)
            modals.Remove(this);
    }

    /// <summary>테마 · 투명도 · 글꼴을 바꿨으면 다시 건다</summary>
    public virtual void ApplySheet()
    {
        Css.SetSheet(this, Widget ? StyleSheets.Widget : StyleSheets.Dialog);
        FontFamily = FxFonts.Default;
        FxScroll.RefreshColors(Resources);
    }

    /// <summary>설정 창이 고르는 동안 이 창에만 테마 · 투명도를 비춰본다 (위젯 창이면 투명도까지)</summary>
    public void PreviewSheet(Ui.Theme theme, double opacity)
    {
        Css.SetSheet(this, StyleSheets.Build(theme, Widget ? opacity : 1.0));
        SheetPreviewed?.Invoke(theme, opacity);
    }

    /// <summary>미리보기로 시트를 갈아 끼웠을 때 — 시트 밖에서 칠한 것(그림 색 같은 것)도 따라가게</summary>
    public event Action<Ui.Theme, double>? SheetPreviewed;

    /// <summary>Scene 의 루트 — 끌어서 옮길 자리이기도 하다</summary>
    public FrameworkElement? Root
    {
        get => Content as FrameworkElement;
        set
        {
            Content = value;
            if (value != null)
                WindowDrag.MakeDraggable(this, value);
        }
    }

    /// <summary>showAndWait — 닫힐 때까지 기다린다. 주인 창 한가운데에 뜬다</summary>
    public void ShowAndWait(Window? owner)
    {
        if (owner != null && owner.IsVisible)
            Owner = owner;
        WindowStartupLocation = Owner != null ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen;
        if (Owner != null)
            Loaded += (_, _) => CenterOn(Owner);
        modals.Add(this);
        try
        {
            ShowDialog();
        }
        finally
        {
            modals.Remove(this);
        }
    }

    /// <summary>띄운 쪽 창 한가운데로. 주인 창이 화면을 덮고 있으면(전체화면) 그 화면 가운데</summary>
    public void CenterOn(Window owner)
    {
        UpdateLayout();
        Left = owner.Left + (owner.ActualWidth - ActualWidth) / 2;
        Top = owner.Top + (owner.ActualHeight - ActualHeight) / 2;
    }

    public void CenterOnScreen()
    {
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Top + (area.Height - ActualHeight) / 2;
    }

    /// <summary>
    /// Esc — 안쪽 칸(할 일 적는 칸 같은 것)이 먼저 받아 먹을 수 있게 거품 단계 끝에서 본다 (Java 판 scene 핸들러)
    /// </summary>
    private void OnEscapeKey(KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Escape)
            return;
        e.Handled = PressEscape();
    }

    /// <summary>Esc 를 먹었으면 true</summary>
    private bool PressEscape()
    {
        if (FindButton(b => b.IsCancel) is { } cancel)
        {
            cancel.Fire();
            return true;
        }
        if (OnEscape != null)
            return OnEscape();
        Close();
        return true;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        OnEscapeKey(e);
        // 한글 조합 중에 친 Enter — 조합이 끝난 뒤에 기본 단추를 누른다 (JavaFX 처럼 Enter 한 번에)
        var ime = e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter;
        // 칸들이 안 먹은 Enter 만 기본 단추로 (여러 줄 칸은 Enter 를 줄바꿈으로 먹는다)
        if (e.Handled || (e.Key != Key.Enter && !ime) || Keyboard.Modifiers != ModifierKeys.None)
            return;
        if (Keyboard.FocusedElement is TextBox { AcceptsReturn: true })
            return;
        if (Keyboard.FocusedElement is FxButton focused && !focused.IsDefault)
            return;
        if (FindButton(b => b.IsDefault) is { } button)
        {
            if (ime)
            {
                Dispatcher.BeginInvoke(button.Fire, System.Windows.Threading.DispatcherPriority.Input);
                return;
            }
            e.Handled = true;
            button.Fire();
        }
    }

    private FxButton? FindButton(Func<FxButton, bool> pick)
    {
        FxButton? found = null;
        Walk(this);
        return found;

        void Walk(DependencyObject d)
        {
            if (found != null)
                return;
            if (d is FxButton b && pick(b) && b.IsVisible && b.IsEnabled)
            {
                found = b;
                return;
            }
            var count = VisualTreeHelper.GetChildrenCount(d);
            for (var i = 0; i < count; i++)
                Walk(VisualTreeHelper.GetChild(d, i));
        }
    }
}

/// <summary>
/// 타이틀바 없는 창을 빈 곳 아무 데나 잡고 끌어서 옮긴다 (Java 판 WindowDrag).
/// 입력칸 · 단추 · 목록 위에서는 시작하지 않는다 — 글자 선택 · 스크롤이 창 끌기로 먹히면 안 돼서. 글자뿐인 이름표는 봐준다.
/// </summary>
public static class WindowDrag
{
    /// <summary>이게 켜진 요소 위에선 창을 끌지 않는다 (스스로 끌리는 판 같은 것)</summary>
    public static readonly DependencyProperty NoDragProperty = DependencyProperty.RegisterAttached(
        "NoDrag", typeof(bool), typeof(WindowDrag), new PropertyMetadata(false));

    public static void SetNoDrag(DependencyObject d, bool v) => d.SetValue(NoDragProperty, v);

    private static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached(
        "Hooked", typeof(bool), typeof(WindowDrag), new PropertyMetadata(false));

    /// <param name="fullTarget">창이 화면을 덮고 있으면 창 대신 옮길 판 (없으면 안 끌린다)</param>
    public static void MakeDraggable(Window window, FrameworkElement root, Func<FrameworkElement?>? fullTarget = null, Func<bool>? covering = null)
    {
        if ((bool)root.GetValue(HookedProperty))
            return;
        root.SetValue(HookedProperty, true);

        Point start = default;
        Vector origin = default;
        FrameworkElement? moving = null;
        var dragging = false;

        root.PreviewMouseLeftButtonDown += (_, e) =>
        {
            dragging = false;
            if (e.Handled || BlocksDrag(e.OriginalSource as DependencyObject, root))
                return;
            if (covering?.Invoke() == true)
            {
                moving = fullTarget?.Invoke();
                if (moving == null || !Visuals.Within(e.OriginalSource as DependencyObject, moving))
                    return;
                var t = moving.RenderTransform as TranslateTransform ?? new TranslateTransform();
                moving.RenderTransform = t;
                start = e.GetPosition(window);
                origin = new Vector(t.X, t.Y);
                dragging = true;
                root.CaptureMouse();
                return;
            }
            moving = null;
            // 창 옮기기는 윈도우에게 맡긴다 (손을 뗄 때까지 돌아오지 않는다)
            root.Dispatcher.BeginInvoke(() =>
            {
                if (Mouse.LeftButton == MouseButtonState.Pressed)
                {
                    try
                    {
                        window.DragMove();
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }
            });
        };
        root.PreviewMouseMove += (_, e) =>
        {
            if (!dragging || moving == null || e.LeftButton != MouseButtonState.Pressed)
                return;
            var now = e.GetPosition(window);
            var t = (TranslateTransform)moving.RenderTransform;
            t.X = origin.X + now.X - start.X;
            t.Y = origin.Y + now.Y - start.Y;
            e.Handled = true;
        };
        root.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (dragging)
                root.ReleaseMouseCapture();
            dragging = false;
        };
    }

    /// <summary>누른 자리가 컨트롤 안이면 창을 끌지 않는다. 글자뿐인 이름표는 봐준다</summary>
    private static bool BlocksDrag(DependencyObject? target, FrameworkElement root)
    {
        for (var n = target; n != null && n != root; n = n is Visual ? VisualTreeHelper.GetParent(n) ?? LogicalTreeHelper.GetParent(n) : LogicalTreeHelper.GetParent(n))
        {
            if ((bool)n.GetValue(NoDragProperty))
                return true;
            if (n is FxButton or FxCheckBox or System.Windows.Controls.Primitives.TextBoxBase or ListBox or ListBoxItem or System.Windows.Controls.Primitives.ScrollBar or Slider or ComboBox or Image { Cursor: not null })
                return true;
            // 손가락 커서를 단 건 누르는 자리다 (콤보 · 사진 말풍선 · 인용 …) — 창을 끌기 시작하면 손 떼는 신호가 안 와 클릭이 먹힌다
            if (n is FrameworkElement { Cursor: { } cursor } && cursor == Cursors.Hand)
                return true;
            if (n is FxLabel)
                continue;
        }
        return false;
    }
}
