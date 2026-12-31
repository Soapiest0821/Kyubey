using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Todo;

namespace Kyubey.Chat;

/// <summary>유우카가 할 일을 적었다고 채팅에 올라오는 카드. 말풍선엔 제목과 내용만 있고, 누르면 마감과 호감도 폭이 작은 창으로 뜬다</summary>
public static class TodoBubble
{
    /// <summary>할 일이 여럿이어도 값들이 한 줄로 서게</summary>
    private const double KeyWidth = 66;

    /// <param name="now">그 할 일의 지금 모습 — 나중에 마감을 고쳤으면 고친 걸 보여주게. 오늘 목록에 없으면 null</param>
    public static FrameworkElement Bubble(ChatHistory.Line line, int theirsIndex, Func<ChatHistory.TodoNote, ChatHistory.TodoNote?>? now, IReadOnlyList<string>? emojis)
    {
        var notes = line.Todos ?? new List<ChatHistory.TodoNote>();
        var body = new FxVBox(3, new FxLabel(TodoCardText.Title, "chat-card-title"));
        foreach (var note in notes)
            body.Add(BubbleText.Of(note.Content));
        var box = ChatPane.BubbleOf(body, line.Mine, theirsIndex, true);
        box.Cursor = Cursors.Hand;
        box.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            // 창이 닫힐 때까지 기다리니, 이 클릭을 다 처리하고 나서 띄운다
            box.Dispatcher.BeginInvoke(() => Show(Window.GetWindow(box), notes.Select(n => now?.Invoke(n) ?? n), emojis));
        };
        return box;
    }

    /// <summary>세부사항 창을 띄우고 닫힐 때까지 기다린다. Esc / Enter 로 닫는다</summary>
    private static void Show(Window? owner, IEnumerable<ChatHistory.TodoNote> notes, IReadOnlyList<string>? emojis)
    {
        var dialog = new FxStage();
        var heading = new FxLabel("📝 할 일", "notice-title");
        var sub = new FxLabel("유우카가 적어 준 할 일이야 · Esc 닫기", "dialog-path-label");
        var close = new FxButton("닫기", "dialog-button") { IsDefault = true };
        close.Click += dialog.Close;
        var buttons = new FxHBox(close) { Alignment = Pos.CenterRight };
        var root = Css.Add(new FxVBox(12, heading, sub, Details(notes, emojis), buttons), "dialog-root");
        root.Padding = new Thickness(16);
        root.Width = 320;
        dialog.Root = root;
        dialog.ContentRendered += (_, _) => close.Focus();
        dialog.ShowAndWait(owner);
    }

    /// <summary>할 일마다 내용 · 마감기한 · 기한 내 수행 · 기한 넘김</summary>
    private static FrameworkElement Details(IEnumerable<ChatHistory.TodoNote> notes, IReadOnlyList<string>? emojis)
    {
        var heart = Affection.EmojiAt(Affection.Tier(0), emojis);
        var root = new FxVBox(8);
        foreach (var note in notes)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            void Row(string name, FrameworkElement right)
            {
                var row = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var left = new FxLabel(name, "chat-card-key") { Margin = new Thickness(0, 2, 16, 2), VerticalAlignment = VerticalAlignment.Center, MinWidth = KeyWidth };
                right.Margin = new Thickness(0, 2, 0, 2);
                right.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetRow(left, row);
                Grid.SetRow(right, row);
                Grid.SetColumn(right, 1);
                grid.Children.Add(left);
                grid.Children.Add(right);
            }
            Row("마감기한", BubbleText.Of(note.Due == 0 ? "없음" : TodoDue.DateText(note.Due)));
            if (note.Due > 0)
            {
                // BubbleText 는 이모지를 컬러 그림으로 바꾸니, 머리말 호감도처럼 글자로 그려 테마 색을 입힌다
                Row("기한 내 수행", new FxLabel(heart + " +" + note.Gain, "chat-card-liking"));
                Row("기한 넘김", new FxLabel(heart + " -" + note.Loss, "chat-card-liking"));
            }
            root.Add(Css.Add(new FxVBox(4, new FxLabel(note.Content, "chat-card-title") { WrapText = true }, grid), "chat-card-detail"));
        }
        return root;
    }
}
