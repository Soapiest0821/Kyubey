using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Win;

namespace Kyubey.Ui;

/// <summary>
/// 화면 아래쪽에 잠깐 떴다 사라지는 한 줄 알림 (Java 판 Toast 그대로).
/// 잘 된 얘기는 여기서 조용히 흘리고 잘못된 얘기만 Notice 로 세운다.
/// 뜨자마자 아까 쓰던 창으로 포커스를 돌려준다 — 캡쳐 직후 Ctrl+V 가 이 알림한테 먹히지 않게.
/// </summary>
public static class Toast
{
    private static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(140);
    private static readonly TimeSpan Stay = TimeSpan.FromSeconds(2.2);
    private const double BottomMargin = 90;

    private static FxStage? showing;

    /// <summary>한 줄 띄우고 알아서 사라지게 둔다</summary>
    public static void Show(string message)
    {
        var stage = Open(message);
        var timer = new DispatcherTimer { Interval = Stay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Close(stage);
        };
        timer.Start();
    }

    /// <summary>일이 끝날 때까지 떠 있는 알림. 돌려받은 걸 부르면 닫힌다 (UI 스레드에서)</summary>
    public static Action Progress(string message)
    {
        var stage = Open(message);
        return () => Close(stage);
    }

    private static FxStage Open(string message)
    {
        if (showing != null)
            Close(showing);

        var previous = Native.GetForegroundWindow();

        var label = new FxLabel(message, "toast-label") { WrapText = true, MaxWidth = 520 };
        var root = Css.Add(new FxStack(label), "toast-root");
        root.Padding = new Thickness(18, 12, 18, 12);
        root.Opacity = 0;

        var stage = new FxStage { Topmost = true, ShowActivated = false };
        stage.Root = root;
        stage.ContentRendered += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            stage.Left = area.Left + (area.Width - stage.ActualWidth) / 2;
            stage.Top = area.Bottom - stage.ActualHeight - BottomMargin;
            Animate(root, 0, 1, null);
            stage.Dispatcher.BeginInvoke(() =>
            {
                if (previous != IntPtr.Zero)
                    Native.SetForegroundWindow(previous);
            });
        };
        stage.Show();
        showing = stage;
        return stage;
    }

    private static void Close(FxStage stage)
    {
        if (showing == stage)
            showing = null;
        if (!stage.IsVisible || stage.Root is not { } root)
            return;
        Animate(root, root.Opacity, 0, stage.Close);
    }

    private static void Animate(UIElement node, double from, double to, Action? then)
    {
        var animation = new DoubleAnimation(from, to, Fade);
        if (then != null)
            animation.Completed += (_, _) => then();
        node.BeginAnimation(UIElement.OpacityProperty, animation);
    }
}
