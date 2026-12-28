using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Kyubey.Core;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Kyubey.Win;

/// <summary>
/// 윈도우 알림 (화면 오른쪽 아래에 떴다가 알림 센터에 쌓이는 그것 — Java 판 WinNotify).
///
/// 트레이 아이콘의 풍선(NotifyIcon.ShowBalloonTip)을 쓴다 — 윈도우 10/11 에선 이게 그대로 토스트 알림으로 뜬다.
/// 알림을 띄우려면 트레이에 아이콘이 하나 서 있어야 해서, 처음 알릴 때 세우고 꺼질 때까지 둔다.
/// 알림을 누르면 onClick (알림마다 따로 준 게 있으면 그것) 을 화면 스레드에서 부른다.
/// </summary>
public sealed partial class WinNotify : IDisposable
{
    /// <summary>알림 발신자를 가르는 ID — Java 판과 같게 (알림 센터 설정이 이걸로 묶인다)</summary>
    private const string AppId = AppInfo.NotifyAppId;

    private readonly string name;
    private readonly Action onClick;
    private Forms.NotifyIcon? icon;
    private Action click;
    private bool broken;

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetCurrentProcessExplicitAppUserModelID(string appId);

    public WinNotify(string name, Action onClick)
    {
        this.name = name;
        this.onClick = onClick;
        click = onClick;
    }

    /// <summary>
    /// 알림에 뜰 발신자 이름과 얼굴을 정한다. 창을 띄우기 전에 한 번 부른다.
    /// HKCU\Software\Classes\AppUserModelId\&lt;ID&gt; 에 이름과 아이콘을 적고 프로세스에 ID 를 붙인다. 실패해도 조용히 넘어간다.
    /// </summary>
    public static void Register(string displayName)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId);
            key.SetValue("DisplayName", displayName);
            if (IconFile() is { } png)
                key.SetValue("IconUri", png);
            SetCurrentProcessExplicitAppUserModelID(AppId);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[notify] 알림 이름을 못 붙였어: " + e.Message);
        }
    }

    /// <summary>위젯 아이콘(images.ico)이 있으면 그 자리</summary>
    public static string? IconPath()
    {
        var path = Path.Combine(Paths.Assets, "img", "images.ico");
        return File.Exists(path) ? path : null;
    }

    /// <summary>레지스트리엔 파일 경로만 적을 수 있어서 아이콘을 %LOCALAPPDATA%\{앱 이름} 에 PNG 로 꺼내 둔다</summary>
    private static string? IconFile()
    {
        var ico = IconPath();
        var root = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (ico == null || root == null)
            return null;
        try
        {
            var file = Path.Combine(root, AppInfo.Name, "notify.png");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var icon = new System.Drawing.Icon(ico, 256, 256);
            using var bitmap = icon.ToBitmap();
            bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            return file;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>화면 스레드에서 부른다</summary>
    public void Show(string title, string message) => Show(title, message, onClick);

    /// <summary>누르면 onClick 대신 이 알림만의 click 을 부른다</summary>
    public void Show(string title, string message, Action click)
    {
        this.click = click;
        var tray = Tray();
        if (tray == null)
            return;
        try
        {
            tray.ShowBalloonTip(5000, string.IsNullOrEmpty(title) ? name : title, string.IsNullOrEmpty(message) ? " " : message, Forms.ToolTipIcon.None);
        }
        catch (Exception)
        {
        }
    }

    private Forms.NotifyIcon? Tray()
    {
        if (icon != null || broken)
            return icon;
        try
        {
            var created = new Forms.NotifyIcon { Text = name, Visible = true };
            var ico = IconPath();
            created.Icon = ico != null ? new System.Drawing.Icon(ico, 16, 16)
                : Environment.ProcessPath is { } exe ? System.Drawing.Icon.ExtractAssociatedIcon(exe) : System.Drawing.SystemIcons.Application;
            // 알림 풍선을 누르거나 트레이 아이콘을 두 번 누르면 들어온다
            created.BalloonTipClicked += (_, _) => Fire();
            created.DoubleClick += (_, _) => Fire();
            icon = created;
        }
        catch (Exception e)
        {
            broken = true;
            System.Diagnostics.Debug.WriteLine("[notify] 트레이에 아이콘을 못 세웠어: " + e.Message);
        }
        return icon;
    }

    private void Fire() => Application.Current?.Dispatcher.BeginInvoke(click);

    public void Dispose()
    {
        if (icon == null)
            return;
        icon.Visible = false;
        icon.Dispose();
        icon = null;
    }
}
