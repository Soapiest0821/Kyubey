using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Chat;

/// <summary>
/// 비밀 쪽지 (Java 판 SecretNote) — 말풍선 자리엔 "💌 비밀 쪽지" 만 보이고, 눌러야 (한 번 또는 두 번 — "설정") 작은 창으로 펼쳐진다.
/// 한 번 열어본 쪽지는 "열어봄" 으로 바뀌지만 계속 다시 열 수 있다. 내가 보낸 쪽지의 opened 는 상대가 읽었는지다.
/// </summary>
public static class SecretNote
{
    /// <summary>접힌 쪽지 말풍선. 상대 쪽지를 처음 열면 line.Opened 를 켜고 onOpened 를 부른다</summary>
    public static FxLabel Bubble(ChatHistory.Line line, string name, bool singleClick, Action? onOpened)
    {
        var how = singleClick ? "눌러서 열기" : "두 번 눌러 열기";
        var state = line.Mine ? (line.Opened ? "읽음" : "아직 안 읽음") : (line.Opened ? "열어봄" : how);
        var label = new FxLabel("💌 비밀 쪽지 · " + state, "chat-bubble", line.Mine ? "chat-mine" : "chat-theirs", "chat-note");
        if (line.Opened)
            Css.Add(label, "chat-note-opened");
        label.Cursor = Cursors.Hand;
        label.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != (singleClick ? 1 : 2))
                return;
            e.Handled = true;
            Show(Window.GetWindow(label), line, name);
            if (line.Mine)
                return;
            var first = !line.Opened;
            line.Opened = true;
            if (first)
                onOpened?.Invoke();
        };
        return label;
    }

    /// <summary>쪽지를 펼쳐 보이고 닫힐 때까지 기다린다. Esc / Enter 로 닫는다</summary>
    public static void Show(Window? owner, ChatHistory.Line line, string name)
    {
        var dialog = new FxStage();
        var heading = new FxLabel(line.Mine ? "💌 내가 보낸 비밀 쪽지" : "💌 " + name + "의 비밀 쪽지", "notice-title");
        var body = BubbleText.Of(line.Text);
        Css.Add(body, "note-body");
        body.MaxWidth = 340;
        var when = new FxLabel(Days.Local(line.At).ToString("M월 d일 tt h:mm", CultureInfo.GetCultureInfo("ko-KR")), "chat-time");
        var close = new FxButton("닫기", "dialog-button-primary") { IsDefault = true };
        close.Click += dialog.Close;
        var buttons = new FxHBox(close) { Alignment = Pos.CenterRight };
        var root = Css.Add(new FxVBox(12, heading, body, when, buttons), "dialog-root", "notice-root");
        root.Padding = new Thickness(18);
        root.MinWidth = 260;
        dialog.Root = root;
        dialog.ContentRendered += (_, _) => close.Focus();
        dialog.ShowAndWait(owner);
    }
}
