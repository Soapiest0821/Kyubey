using System.Windows;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Ui;

/// <summary>
/// 위젯이 뭔가 안 됐다고 말할 때 뜨는 작은 창 (Java 판 Notice 그대로).
/// 시스템 창 대신 등록 창이랑 같은 옷을 입혔다. 닫는 건 Enter / Esc / 단추 아무거나.
/// </summary>
public static class Notice
{
    /// <summary>경고 한 줄 띄우고, 닫을 때까지 기다린다</summary>
    public static void Warn(Window? owner, string message) => Show(owner, "🚨 잠깐!", message);

    /// <summary>경고가 아닌 알림 한 줄을 띄우고, 닫을 때까지 기다린다</summary>
    public static void Info(Window? owner, string message) => Show(owner, "✨ 알려줄게", message);

    private static void Show(Window? owner, string heading, string message)
    {
        var popup = new FxStage();

        var title = new FxLabel(heading, "notice-title");
        var body = new FxLabel(message, "notice-message") { WrapText = true, MaxWidth = 300 };

        var ok = new FxButton("알겠어!", "dialog-button-primary") { IsDefault = true };
        ok.Click += popup.Close;

        var buttonBox = new FxVBox(ok) { Alignment = Pos.CenterRight };

        var root = Css.Add(new FxVBox(14, title, body, buttonBox), "dialog-root", "notice-root");
        root.Padding = new Thickness(22);
        root.Alignment = Pos.CenterLeft;
        root.MaxWidth = 340;

        popup.Root = root;
        popup.ContentRendered += (_, _) => ok.Focus();
        popup.ShowAndWait(owner);
    }

    /// <summary>물어보고 고른 단추의 순서를 돌려준다. 첫 단추가 기본(Enter)이고, Esc 로 닫으면 -1</summary>
    public static int Ask(Window? owner, string message, params string[] choices)
    {
        var popup = new FxStage();

        var title = new FxLabel("🤔 어떡할까?", "notice-title");
        var body = new FxLabel(message, "notice-message") { WrapText = true, MaxWidth = 300 };

        var picked = -1;
        var buttonBox = new FxHBox(8) { Alignment = Pos.CenterRight };
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var btn = new FxButton(choices[i], i == 0 ? "dialog-button-primary" : "dialog-button") { IsDefault = i == 0 };
            btn.Click += () =>
            {
                picked = index;
                popup.Close();
            };
            buttonBox.Add(btn);
        }

        var root = Css.Add(new FxVBox(14, title, body, buttonBox), "dialog-root", "notice-root");
        root.Padding = new Thickness(22);
        root.Alignment = Pos.CenterLeft;

        popup.Root = root;
        popup.ContentRendered += (_, _) =>
        {
            if (buttonBox.Children.Count > 0 && buttonBox.Children[0] is FxButton first)
                first.Focus();
        };
        popup.ShowAndWait(owner);
        return picked;
    }
}
