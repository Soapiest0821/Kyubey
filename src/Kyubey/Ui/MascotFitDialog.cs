using System.Windows;
using System.Windows.Media;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Ui;

/// <summary>
/// 기본 마도카보다 옆으로 넓은 그림을 골랐을 때 어떻게 세울지 묻는 창 (Java 판 MascotFitDialog 그대로).
/// 가로에 맞추기 / 왼쪽으로 넓게 — 위젯 오른쪽 아래 모서리처럼 작게 그려 나란히 보여준다. 점선 네모가 기본 마도카 자리.
/// </summary>
public static class MascotFitDialog
{
    private const double Scale = 0.6;
    private const double StageWidth = 240;
    private const double StageHeight = 130;
    private const double StageMargin = 12 * Scale;

    /// <summary>가로에 맞추면 true, 왼쪽으로 넓게면 false, Esc 면 null</summary>
    public static bool? Ask(Window? owner, ImageSource? image, string name, bool current)
    {
        var popup = new FxStage();
        var title = new FxLabel("🖼 " + name + " 그림 크기", "notice-title");
        var body = new FxLabel("기본 마도카보다 옆으로 넓은 그림이야. 어떻게 세울까?\n점선이 기본 마도카 자리야.", "notice-message") { WrapText = true };

        bool? picked = null;
        var width = Card(image, true, "가로에 맞추기", "마도카 너비 안에 쏙. 대신 키가 작아져", current);
        var height = Card(image, false, "왼쪽으로 넓게", "마도카 키 그대로. 넘치는 만큼 왼쪽을 가려", !current);
        width.Click += () =>
        {
            picked = true;
            popup.Close();
        };
        height.Click += () =>
        {
            picked = false;
            popup.Close();
        };
        var cards = new FxHBox(12, width, height);

        var root = Css.Add(new FxVBox(14, title, body, cards), "dialog-root", "notice-root");
        root.Padding = new Thickness(22);
        root.Alignment = Pos.CenterLeft;

        popup.Root = root;
        popup.ContentRendered += (_, _) => (current ? width : height).Focus();
        popup.ShowAndWait(owner);
        return picked;
    }

    private static FxButton Card(ImageSource? image, bool fitWidth, string label, string hint, bool selected)
    {
        var view = FxImages.View(image);
        view.Height = Settings.MascotHeight * Scale;
        if (fitWidth)
            view.MaxWidth = Settings.MascotWidth * Scale;
        view.Stretch = Stretch.Uniform;

        var slot = new FxRegion("fit-slot") { Width = Settings.MascotWidth * Scale, Height = Settings.MascotHeight * Scale };

        var stage = Css.Add(new FxStack(view, slot), "fit-stage");
        stage.Width = StageWidth;
        stage.Height = StageHeight;
        foreach (var node in new FrameworkElement[] { view, slot })
        {
            FxStack.SetAlignment(node, Pos.BottomRight);
            node.Margin = new Thickness(0, 0, StageMargin, StageMargin);
        }
        // 왼쪽으로 칸 밖까지 삐져나가는 그림은 칸 끝에서 자른다
        stage.Clip = new RectangleGeometry(new Rect(0, 0, StageWidth, StageHeight), 8, 8);

        var name = new FxLabel(label, "dialog-label");
        var sub = new FxLabel(hint, "dialog-path-label") { WrapText = true, MaxWidth = StageWidth };
        var content = new FxVBox(8, stage, name, sub) { Alignment = Pos.TopLeft };

        var card = new FxButton("", "fit-card") { Graphic = content, GraphicOnly = true };
        if (selected)
            Css.Add(card, "fit-card-current");
        return card;
    }
}
