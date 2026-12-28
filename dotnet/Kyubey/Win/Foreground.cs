namespace Kyubey.Win;

/// <summary>
/// 우리 창을 진짜로 앞으로 끌어와서 키보드 포커스까지 쥐여준다 (Java 판 Foreground 와 같은 수법).
///
/// 윈도우는 "방금 입력을 받은 프로세스" 만 남의 창을 밀어내고 앞으로 나오게 해준다(포그라운드 잠금).
/// 그래서 지금 앞에 있는 창의 스레드에 잠깐 입력 큐를 붙여서(AttachThreadInput) SetForegroundWindow 를 부르고,
/// 그래도 막히면 Alt 를 한 번 눌렀다 떼서 마지막 입력을 우리 걸로 만든 뒤 한 번 더 해본다.
/// UI 스레드에서 불러야 한다.
/// </summary>
public static class Foreground
{
    public static void Force(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;
        try
        {
            var me = Native.GetCurrentThreadId();
            if (Take(me, hwnd))
                return;
            Native.keybd_event(Native.VK_MENU, 0, 0, UIntPtr.Zero);
            Native.keybd_event(Native.VK_MENU, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
            Take(me, hwnd);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[focus] 창을 앞으로 못 끌어왔어: " + e.Message);
        }
    }

    private static bool Take(uint me, IntPtr hwnd)
    {
        var fg = Native.GetForegroundWindow();
        if (fg == hwnd)
            return true;
        var them = fg == IntPtr.Zero ? 0 : Native.GetWindowThreadProcessId(fg, IntPtr.Zero);
        var attached = them != 0 && them != me && Native.AttachThreadInput(me, them, true);
        try
        {
            Native.BringWindowToTop(hwnd);
            Native.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
                Native.AttachThreadInput(me, them, false);
        }
        return Native.GetForegroundWindow() == hwnd;
    }
}
