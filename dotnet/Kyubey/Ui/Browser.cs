using System.Diagnostics;

namespace Kyubey.Ui;

/// <summary>기본 브라우저로 연다 (Java 판 MarkdownView.openInBrowser). 못 열어도 위젯이 죽을 이유는 없다</summary>
public static class Browser
{
    public static void Open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
        }
    }
}
