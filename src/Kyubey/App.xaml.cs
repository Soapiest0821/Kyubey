using System.Diagnostics;
using System.Threading;
using System.Windows;

namespace Kyubey;

/// <summary>
/// 하나만 뜬다 — 둘이 뜨면 Win+Alt+Space 를 서로 뺏는다.
/// 이미 떠 있으면 그쪽 창을 불러내고 이쪽은 조용히 끈다.
///
/// "restart" 로 다시 켤 땐 "--after &lt;pid&gt;" 를 받아서, 옛 창이 단축키를 놓을 때까지 기다린다.
/// </summary>
public partial class App : Application
{
    private const string MutexName = AppInfo.InstanceId + ".Single";
    private const string ShowEventName = AppInfo.InstanceId + ".Show";

    private Mutex? single;
    private EventWaitHandle? showSignal;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // 화면 하나가 엎어져도 위젯까지 꺼지진 않게 — 남겨두고 넘어간다 (Java 판은 FX 스레드 예외를 찍고 계속 돈다)
        DispatcherUnhandledException += (_, ex) =>
        {
            LogCrash(ex.Exception);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => LogCrash(ex.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            LogCrash(ex.Exception);
            ex.SetObserved();
        };
        // 얇은 테마 색 스크롤바 · 글꼴을 모든 창에 (Java 판 style.css 의 .scroll-bar · * 와 같은 몫)
        Core.Settings.Saved += s => Fx.StyleSheets.Load(s);
        Chat.WebPicture.Keep = (bytes, dir) => Dispatcher.Invoke(() => Chat.ChatImage.Load(bytes)) is { } image
            ? Dispatcher.Invoke(() => Chat.ChatImage.Save(image, dir)) : null;
        var look = Core.Settings.Load();
        Fx.StyleSheets.Load(look);
        Fx.FxScroll.InstallScrollBarStyle(Resources);
        Resources["UiFont"] = Fx.FxFonts.Default;

        var test = Array.IndexOf(e.Args, "--selftest");
        if (test >= 0 && test + 1 < e.Args.Length)
        {
            SelfTest.Run(e.Args[test + 1]);
            Shutdown();
            return;
        }
        var render = Array.IndexOf(e.Args, "--render");
        if (render >= 0 && render + 1 < e.Args.Length)
        {
            SelfTest.Render(e.Args[render + 1], render + 2 < e.Args.Length ? e.Args[render + 2] : "chat");
            Shutdown();
            return;
        }
        WaitForPrevious(e.Args);

        single = new Mutex(true, MutexName, out var first);
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        if (!first)
        {
            showSignal.Set();
            Shutdown();
            return;
        }

        // 윈도우 알림 머리에 위젯 이름이 뜨게 (창을 띄우기 전에 해야 먹는다)
        Win.WinNotify.Register(AppInfo.NotifyName);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        Core.Updater.Check(window);

        // 두 번째로 띄운 쪽이 깨우면 창을 부른다
        var signal = showSignal;
        new Thread(() =>
        {
            while (signal.WaitOne())
                Dispatcher.BeginInvoke(new Action(window.Reveal));
        }) { IsBackground = true, Name = "show-signal" }.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Core.LateWriter.SettleAll();
        single?.Dispose();
        base.OnExit(e);
    }

    private static readonly Dictionary<string, (long At, int Skipped)> logged = new();
    private const long SameCrashGapMs = 60_000;

    /// <summary>엎어진 걸 Home\crash.log 에 쌓는다. 그리다 난 예외는 초당 수십 번씩 되풀이되니, 같은 건 1분에 한 번만 적고 건너뛴 수를 남긴다</summary>
    private static void LogCrash(Exception? e)
    {
        if (e == null)
            return;
        var skipped = 0;
        lock (logged)
        {
            var key = e.GetType().FullName + "|" + e.Message;
            var now = Environment.TickCount64;
            if (logged.TryGetValue(key, out var last))
            {
                if (now - last.At < SameCrashGapMs)
                {
                    logged[key] = (last.At, last.Skipped + 1);
                    return;
                }
                skipped = last.Skipped;
            }
            logged[key] = (now, 0);
        }
        try
        {
            var log = System.IO.Path.Combine(Core.Paths.Home, "crash.log");
            System.IO.File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {(skipped > 0 ? $"(같은 예외 {skipped}번 건너뜀) " : "")}{e}" + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception)
        {
        }
    }

    private static void WaitForPrevious(string[] args)
    {
        var at = Array.IndexOf(args, "--after");
        if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out var pid))
            return;
        try
        {
            using var previous = Process.GetProcessById(pid);
            previous.WaitForExit(10_000);
        }
        catch (ArgumentException)
        {
            // 벌써 꺼졌다
        }
    }
}
