using System.IO;
using System.Text;
using System.Windows;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Ui;

/// <summary>
/// /patch 로 여는 패치 노트 창 (Java 판 PatchNotesDialog 그대로). 루트의 PATCHNOTES.md 를 그대로 읽어 그린다.
/// 위젯이 전체화면이면 창을 크게 띄우고 버전마다 칸을 나눈다.
/// </summary>
public static class PatchNotesDialog
{
    private const double Width = 520;
    private const double Height = 560;
    private const double FullWidth = 900;
    private const double FullHeight = 820;

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "PATCHNOTES.md");

    public static void Show(Window? owner, bool full)
    {
        var popup = new FxStage();
        var title = new FxLabel("📜 패치 노트", "notice-title");

        var notes = new MarkdownView();
        if (full)
            notes.SetSectionLevel(2);
        notes.SetMarkdown(Read());
        FxBox.SetGrow(notes, true);

        var ok = new FxButton("닫기", "dialog-button-primary") { IsDefault = true };
        ok.Click += popup.Close;
        var buttonBox = new FxHBox(ok) { Alignment = Pos.CenterRight };

        var root = Css.Add(new FxVBox(14, title, notes, buttonBox), "dialog-root", "notice-root");
        root.Padding = new Thickness(22);
        root.Width = full ? FullWidth : Width;
        root.Height = full ? FullHeight : Height;

        popup.Root = root;
        popup.ContentRendered += (_, _) => ok.Focus();
        popup.ShowAndWait(owner);
    }

    private static string Read()
    {
        try
        {
            return File.ReadAllText(FilePath, Encoding.UTF8);
        }
        catch (IOException)
        {
            return "패치 노트를 못 읽었어 (PATCHNOTES.md)";
        }
    }
}
