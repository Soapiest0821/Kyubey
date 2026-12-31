using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Chat;

/// <summary>
/// 오른쪽 탭의 지난 대화에서 하나를 누르면 뜨는 창 — "채팅 삭제" 로 지운 대화들을 꺼내 본다 (Java 판 ChatArchiveDialog).
/// 왼쪽에 지운 대화 목록(최근 것부터), 고르면 오른쪽에 그때 말풍선이 그대로 그려진다. 보기만 한다.
/// 고른 대화를 지울 때의 호감도를 제목 옆에 띄우고, 두 번 누르면 그때 오르내린 이유들이 펼쳐진다.
/// </summary>
public static class ChatArchiveDialog
{
    private static readonly CultureInfo korean = CultureInfo.GetCultureInfo("ko-KR");
    private const double ListWidth = 140;
    private const double BubbleWidth = 200;

    public static void Show(Window? owner, List<ChatArchive.Entry> entries, ChatArchive.Entry initial, string name,
        bool noteSingleClick, IReadOnlyList<string>? likingEmojis, Func<Affection.Change, bool> revealed)
    {
        var dialog = new FxStage();

        var heading = new FxLabel("📜 지난 대화", "notice-title");
        var liking = new FxLabel("", "chat-liking") { Visibility = Visibility.Collapsed };
        var top = new FxHBox(10, heading, liking) { Alignment = Pos.CenterLeft };
        var sub = new FxLabel("채팅 삭제로 지운 대화들이야. 보기만 할 수 있어 · Esc 닫기", "dialog-path-label") { WrapText = true };

        var log = new FxVBox(8) { Padding = new Thickness(4, 6, 4, 6) };
        var scroll = new FxScroll(log, "chat-scroll") { FitToWidth = true };
        FxBox.SetGrow(scroll, true);

        var rows = new Dictionary<ChatHistory.Line, FrameworkElement>();
        var list = Css.Add(new FxListView<ChatArchive.Entry>(), "dialog-alias-list");
        list.Width = ListWidth;
        list.Placeholder = new FxLabel("아직 지운 대화가 없어");
        list.CellFactory = (cell, entry) => cell.Text = Summary(entry);
        list.SetAll(entries);
        list.SelectionChanged += (_, _) =>
        {
            var entry = list.Selected;
            Render(log, rows, entry, name, noteSingleClick, scroll, likingEmojis);
            ShowLiking(liking, entry, likingEmojis);
            // 긴 대화는 끝에서부터 읽는 게 보통이라 맨 아래로
            scroll.Dispatcher.BeginInvoke(scroll.ScrollToEnd, DispatcherPriority.Loaded);
        };

        var body = new FxHBox(12, list, scroll);
        FxBox.SetGrow(body, true);

        var close = new FxButton("닫기", "dialog-button");
        close.Click += dialog.Close;
        var buttons = new FxHBox(close) { Alignment = Pos.CenterRight };

        liking.Cursor = Cursors.Hand;
        liking.MouseLeftButtonDown += (_, e) =>
        {
            var entry = list.Selected;
            if (e.ClickCount != 2 || entry?.Affection == null)
                return;
            e.Handled = true;
            AffectionDialog.Show(dialog, entry.Affection.Value, entry.Affection.History ?? new List<Affection.Change>(), likingEmojis, revealed,
                change =>
                {
                    var line = ChatPane.LineOf(entry.Lines, change);
                    if (line == null || !rows.TryGetValue(line, out var row))
                        return false;
                    ChatPane.ScrollTo(scroll, row);
                    return true;
                });
        };

        var root = Css.Add(new FxVBox(12, top, sub, body, buttons), "dialog-root");
        root.Padding = new Thickness(16);
        root.Width = 480;
        root.Height = 320;

        dialog.Root = root;
        dialog.ContentRendered += (_, _) =>
        {
            var at = entries.IndexOf(initial);
            list.Select(at);
            list.ScrollTo(at);
            list.Focus();
        };
        dialog.ShowAndWait(owner);
    }

    /// <summary>목록 한 칸: 마지막으로 말이 오간 날과 줄 수 ("9월 28일 · 42줄"). 올해가 아니면 연도까지 짧게</summary>
    public static string Summary(ChatArchive.Entry entry)
    {
        if (entry.Lines.Count == 0)
            return "0줄";
        var last = Days.Local(entry.Lines[^1].At);
        var day = last.Year == DateTime.Now.Year ? last.ToString("M월 d일", korean) : last.ToString("yyyy.M.d.", korean);
        return day + " · " + entry.Lines.Count + "줄";
    }

    private static void ShowLiking(FxLabel label, ChatArchive.Entry? entry, IReadOnlyList<string>? emojis)
    {
        var has = entry?.Affection != null;
        if (has)
            label.Text = Affection.Emoji(entry!.Affection!.Value, emojis) + " " + entry.Affection.Value;
        label.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void Render(FxVBox log, Dictionary<ChatHistory.Line, FrameworkElement> rows, ChatArchive.Entry? entry,
        string name, bool noteSingleClick, FxScroll scroll, IReadOnlyList<string>? emojis)
    {
        log.Children.Clear();
        rows.Clear();
        if (entry == null)
            return;

        DateOnly? drawnDay = null;
        var theirs = 0;
        foreach (var line in entry.Lines)
        {
            if (line.Hidden)
                continue;
            var when = Days.Local(line.At);
            var day = DateOnly.FromDateTime(when);
            if (day != drawnDay)
            {
                drawnDay = day;
                log.Add(ChatPane.DateMark(day));
            }
            var l = line;
            void Jump()
            {
                if (ChatPane.ReplyOrigin(entry.Lines, l) is { } origin && rows.TryGetValue(origin, out var row))
                    ChatPane.ScrollTo(scroll, row);
            }
            var r = Bubble(line, when, name, noteSingleClick, theirs, Jump, emojis);
            rows[line] = r;
            log.Add(r);
            if (!line.Mine)
                theirs++;
        }
    }

    private static FrameworkElement Bubble(ChatHistory.Line line, DateTime at, string name, bool noteSingleClick, int theirsIndex, Action jump, IReadOnlyList<string>? emojis)
    {
        var mine = line.Mine;
        FrameworkElement label;
        if (line.Image != null && ChatImage.Bubble(line) is { } picture)
        {
            label = picture;
            ChatImage.OfferOriginal(picture, line.Image, line.PictureSource);
        }
        else if (line.File != null)
        {
            label = ChatFileView.Bubble(line, theirsIndex);
        }
        else if (line.Note)
        {
            label = SecretNote.Bubble(line, name, noteSingleClick, null);
        }
        else if (line.Todo)
        {
            label = TodoBubble.Bubble(line, theirsIndex, null, emojis);
        }
        else
        {
            label = ChatPane.TextBubble(line.Text, mine, theirsIndex);
        }
        label.MaxWidth = BubbleWidth;
        var body = ChatPane.WithReaction(ChatPane.WithQuote(label, line, name, jump), ChatPane.ReactionChip(line), ChatPane.HeartChip(line), name, mine);

        var time = new FxLabel(at.ToString("tt h:mm", korean), "chat-time") { VerticalAlignment = VerticalAlignment.Bottom };
        var row = new FxHBox(4) { Alignment = mine ? Pos.BottomRight : Pos.BottomLeft };
        if (mine)
            row.Add(time, body);
        else
            row.Add(body, time);
        return row;
    }
}
