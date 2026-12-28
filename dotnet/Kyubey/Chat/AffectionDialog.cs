using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Chat;

/// <summary>
/// 수다 화면 머리말의 호감도를 두 번 누르면 뜨는 창 — 호감도가 왜 오르내렸는지 모아 본다 (Java 판 AffectionDialog).
/// 한 줄에 바뀐 만큼, 속마음 한마디, 그때 시각. 최근 것부터. 아직 못 보는 이유는 자물쇠로 가린다.
/// 한 줄을 두 번 누르면 창을 닫고 그때 그 말풍선으로 간다 (jump).
/// </summary>
public static class AffectionDialog
{
    private static readonly CultureInfo korean = CultureInfo.GetCultureInfo("ko-KR");
    private const double MinDeltaWidth = 28;
    private const double DeltaCharWidth = 10;

    public static void Show(Window? owner, int liking, IReadOnlyList<Affection.Change> history, IReadOnlyList<string>? emojis,
        Func<Affection.Change, bool> revealed, Func<Affection.Change, bool> jump)
    {
        var dialog = new FxStage();

        var heading = new FxLabel(Affection.Emoji(liking, emojis) + " 호감도 " + liking, "notice-title");
        var locked = history.Any(c => !revealed(c));
        var sub = new FxLabel(locked
            ? $"오늘 오르내린 이유는 잠겨 있어 · 내일 아침 {Days.DayStartsAt}시에 열려 · 두 번 누르면 그 말로 가 · Esc 닫기"
            : "호감도가 오르내린 이유야 · 두 번 누르면 그 말로 가 · Esc 닫기", "dialog-path-label") { WrapText = true };

        var newestFirst = history.Reverse().ToList();
        var longest = history.Count == 0 ? 0 : history.Max(c => Signed(c.Delta).Length);
        var deltaWidth = Math.Max(MinDeltaWidth, longest * DeltaCharWidth);

        var list = Css.Add(new FxListView<Affection.Change>(), "dialog-alias-list");
        list.Placeholder = new FxLabel("아직 오르내린 적이 없어");
        list.CellFactory = (cell, change) =>
        {
            cell.Text = "";
            cell.Graphic = Row(change, revealed(change), deltaWidth);
            cell.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2 && jump(change))
                    dialog.Close();
            };
        };
        list.SetAll(newestFirst);
        FxBox.SetGrow(list, true);

        var close = new FxButton("닫기", "dialog-button");
        close.Click += dialog.Close;
        var buttons = new FxHBox(close) { Alignment = Pos.CenterRight };

        var root = Css.Add(new FxVBox(12, heading, sub, list, buttons), "dialog-root");
        root.Padding = new Thickness(16);
        root.Width = 480;
        root.Height = 320;

        dialog.Root = root;
        dialog.ContentRendered += (_, _) => list.Focus();
        dialog.ShowAndWait(owner);
    }

    /// <summary>"+2  헤헤 고민 들어줘서 고마워!        10월 12일 오후 3:04" — 이유가 길면 여러 줄로</summary>
    private static FrameworkElement Row(Affection.Change change, bool revealed, double deltaWidth)
    {
        var delta = new FxLabel(Signed(change.Delta), change.Delta > 0 ? "liking-up" : "liking-down") { MinWidth = deltaWidth };
        var text = !revealed ? "🔒 아직 잠겨 있어" : string.IsNullOrWhiteSpace(change.Reason) ? "(말 없이)" : change.Reason;
        var reason = new FxLabel(text, revealed ? "liking-reason" : "liking-locked") { WrapText = true, MinWidth = 0 };
        var when = new FxLabel(Format(change.At), "chat-time");

        var grid = new System.Windows.Controls.Grid();
        grid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
        reason.Margin = new Thickness(8, 0, 8, 0);
        delta.VerticalAlignment = VerticalAlignment.Top;
        when.VerticalAlignment = VerticalAlignment.Top;
        System.Windows.Controls.Grid.SetColumn(reason, 1);
        System.Windows.Controls.Grid.SetColumn(when, 2);
        grid.Children.Add(delta);
        grid.Children.Add(reason);
        grid.Children.Add(when);
        grid.HorizontalAlignment = HorizontalAlignment.Stretch;
        return grid;
    }

    private static string Signed(int delta) => (delta > 0 ? "+" : "") + delta;

    private static string Format(long at)
    {
        var when = Days.Local(at);
        return when.ToString(when.Year == DateTime.Now.Year ? "M월 d일 tt h:mm" : "yyyy.M.d. tt h:mm", korean);
    }
}
