using System.Windows.Interop;

namespace Kyubey.Win;

/// <summary>
/// 윈도우 전역 단축키 (Win+Alt+Space 위젯 부르기, Win+Alt+Z 화면 자르기).
///
/// RegisterHotKey 는 "이 조합이 눌리면 알려줘" 만 등록한다 — 모든 키를 엿보는 전역 후킹과 달리
/// 이 조합 말고는 아무것도 안 받는다. 메시지만 받는 숨은 창(HWND_MESSAGE)을 UI 스레드에 하나 만들어
/// 거기 걸어두니, 눌렸다는 알림도 UI 스레드에서 온다 (Java 판처럼 runLater 로 넘길 필요가 없다).
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    public const uint VK_SPACE = 0x20;
    public const uint VK_Z = 0x5A;

    /// <summary>위젯 단축키를 이 PC 에서만 바꾸는 파일 (Paths.Home). A~Y, 0~9 중 한 글자를 적는다. 없으면 Space</summary>
    private const string OpenKeyFile = "hotkey.txt";

    /// <summary>이 PC 의 위젯 단축키 글자. 바꾼 적이 없거나 쓸 수 없는 값이면 null</summary>
    private static char? CustomOpenKey()
    {
        var file = System.IO.Path.Combine(Core.Paths.Home, OpenKeyFile);
        if (!System.IO.File.Exists(file))
            return null;
        try
        {
            var key = System.IO.File.ReadAllText(file).Trim().ToUpperInvariant();
            // Z 는 화면 자르기가 쓰고 있다
            if (key.Length == 1 && (key[0] is >= 'A' and <= 'Y' or >= '0' and <= '9'))
                return key[0];
            System.Diagnostics.Debug.WriteLine("[hotkey] hotkey.txt 값을 쓸 수 없어서 Space 로 둘게: " + key);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[hotkey] hotkey.txt 를 못 읽었어: " + e.Message);
        }
        return null;
    }

    /// <summary>위젯 단축키의 가상 키 코드. 영문 대문자와 숫자는 글자 코드가 곧 가상 키 코드다</summary>
    public static uint OpenVk() => CustomOpenKey() is { } key ? key : VK_SPACE;

    /// <summary>위젯 단축키 이름 ("Win+Alt+Space")</summary>
    public static string OpenName() => "Win+Alt+" + (CustomOpenKey()?.ToString() ?? "Space");

    /// <param name="Vk">가상 키 코드 (VK_*)</param>
    /// <param name="Name">못 걸렸을 때 누구 얘기인지 ("Win+Alt+Z")</param>
    public sealed record Hotkey(uint Vk, string Name, Action OnPress);

    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private readonly HwndSource source;
    private readonly Dictionary<int, Action> handlers = new();

    private GlobalHotkey()
    {
        var parameters = new HwndSourceParameters("Kyubey.Hotkeys") { ParentWindow = HWND_MESSAGE, WindowStyle = 0 };
        source = new HwndSource(parameters);
        source.AddHook(WndProc);
    }

    /// <summary>
    /// 넘긴 단축키들을 Win+Alt 조합으로 건다. 하나가 막혀도 나머지는 건다.
    /// </summary>
    /// <param name="missed">못 건 단축키 이름들</param>
    public static GlobalHotkey Register(out List<string> missed, params Hotkey[] hotkeys)
    {
        var hub = new GlobalHotkey();
        missed = new List<string>();
        for (var i = 0; i < hotkeys.Length; i++)
        {
            var id = i + 1;
            var ok = Native.RegisterHotKey(hub.source.Handle, id,
                Native.MOD_WIN | Native.MOD_ALT | Native.MOD_NOREPEAT, hotkeys[i].Vk);
            if (ok)
                hub.handlers[id] = hotkeys[i].OnPress;
            else
                missed.Add(hotkeys[i].Name);
        }
        return hub;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && handlers.TryGetValue(wParam.ToInt32(), out var onPress))
        {
            handled = true;
            try
            {
                onPress();
            }
            catch (Exception e)
            {
                System.Diagnostics.Debug.WriteLine("[hotkey] " + e);
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        foreach (var id in handlers.Keys)
            Native.UnregisterHotKey(source.Handle, id);
        handlers.Clear();
        source.Dispose();
    }
}
