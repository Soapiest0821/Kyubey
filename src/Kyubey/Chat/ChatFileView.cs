using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Kyubey.Core;
using Kyubey.Ui;

namespace Kyubey.Chat;

/// <summary>수다에 오간 문서(ChatFile)를 화면에 그리고 여는 쪽</summary>
public static class ChatFileView
{
    /// <summary>파일 이름과 크기를 적은 말풍선. 누르면 연다</summary>
    public static FrameworkElement Bubble(ChatHistory.Line line, int theirsIndex)
    {
        var info = new FileInfo(Paths.Resolve(line.File));
        var under = ChatFile.Ext(info.Name).ToUpperInvariant() + (info.Exists ? " · " + SizeOf(info.Length) : " · 파일이 없어졌어");
        var box = ChatPane.TextBubble("📄 " + ChatFile.NameOf(line) + "\n" + under, line.Mine, theirsIndex, true);
        box.Cursor = Cursors.Hand;
        box.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Open(line.File);
        };
        return box;
    }

    private static string SizeOf(long bytes) =>
        bytes < 1024 ? bytes + "B" : bytes < 1024 * 1024 ? bytes / 1024 + "KB" : (bytes / 1024.0 / 1024).ToString("0.0") + "MB";

    /// <summary>PDF · 오피스 문서는 기본 앱으로, 나머지는 메모장으로 — 기본 앱에 맡기면 .bat · .js 같은 건 실행돼 버린다</summary>
    public static void Open(string? path)
    {
        var file = Paths.Resolve(path);
        if (!File.Exists(file))
        {
            Toast.Show("파일이 없어졌어");
            return;
        }
        try
        {
            if (ChatFile.IsPdf(file) || ChatFile.IsOffice(file))
                Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file } });
        }
        catch (Exception)
        {
            Toast.Show("파일을 못 열었어");
        }
    }
}
