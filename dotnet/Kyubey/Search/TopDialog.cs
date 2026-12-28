using System.Windows;
using System.Windows.Input;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Search;

/// <summary>
/// /top 으로 여는 많이 쓴 명령어 랭킹 창 (Java 판 TopDialog 그대로). 1~3 등은 메달 그림, 그 밑은 숫자.
/// 횟수가 같으면 공동 순위 (1, 1, 3). 줄을 두 번 누르거나 Enter 면 그 명령어를 돌려준다.
/// </summary>
public static class TopDialog
{
    private const double Width = 420;
    private const double Height = 460;
    private const double FullWidth = 600;
    private const double FullHeight = 680;
    private const double MedalSize = 20;
    private const double FullMedalSize = 30;
    private static readonly string[] medals = { "🥇", "🥈", "🥉" };

    /// <summary>고른 명령어, 그냥 닫았으면 null</summary>
    public static string? Show(Window? owner, List<History.Entry> entries, bool full)
    {
        var popup = new FxStage();
        string? picked = null;
        var ranks = Ranks(entries);
        var medalSize = full ? FullMedalSize : MedalSize;

        var title = new FxLabel("🔥 많이 쓴 명령어", "notice-title");

        var list = new FxListView<History.Entry>();
        list.SetAll(entries);
        FxBox.SetGrow(list, true);
        list.CellFactory = (cell, item) =>
        {
            cell.Text = "";
            var rank = ranks[cell.Index];
            var rankLabel = new FxLabel();
            if (rank <= medals.Length && Emoji.View(medals[rank - 1], medalSize) is { } medal)
                rankLabel.Graphic = medal;
            else
                rankLabel.Text = rank <= medals.Length ? medals[rank - 1] : rank + ".";
            rankLabel.MinWidth = medalSize + 16;
            var cmd = new FxLabel(item.Cmd);
            var count = new FxLabel(item.Count + "번");
            var row = new FxHBox(8, rankLabel, cmd, FxRegion.Spacer(), count) { Alignment = Pos.CenterLeft };
            cell.Graphic = row;
            row.HorizontalAlignment = HorizontalAlignment.Stretch;
            cell.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount < 2)
                    return;
                picked = item.Cmd;
                popup.Close();
            };
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && list.Selected is { } entry)
            {
                e.Handled = true;
                picked = entry.Cmd;
                popup.Close();
            }
        };

        var ok = new FxButton("닫기", "dialog-button-primary");
        ok.Click += popup.Close;
        var buttonBox = new FxHBox(ok) { Alignment = Pos.CenterRight };

        var root = Css.Add(new FxVBox(14, title, list, buttonBox), "dialog-root", "notice-root");
        root.Padding = new Thickness(22);
        root.Width = full ? FullWidth : Width;
        root.Height = full ? FullHeight : Height;
        if (full)
            Css.SetInline(root, "-fx-font-size: 17px;");

        popup.Root = root;
        popup.ContentRendered += (_, _) =>
        {
            list.Focus();
            list.Select(0);
        };
        popup.ShowAndWait(owner);
        return picked;
    }

    /// <summary>줄마다 순위 (1부터). 횟수가 앞 줄과 같으면 앞 줄 순위 그대로</summary>
    private static int[] Ranks(List<History.Entry> entries)
    {
        var ranks = new int[entries.Count];
        for (var i = 0; i < ranks.Length; i++)
            ranks[i] = i > 0 && entries[i].Count == entries[i - 1].Count ? ranks[i - 1] : i + 1;
        return ranks;
    }
}
