using System.Windows;
using System.Windows.Media;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Ui;

/// <summary>
/// 이모지 고르기 판 (Java 판 EmojiPicker) — 수다 입력칸 오른쪽 단추와 말풍선 반응이 같이 쓴다.
/// 그림은 Emoji 가 Noto PNG 로 그린다. 분류는 자주 쓸 만한 것만 추려뒀다.
/// </summary>
public static class EmojiPicker
{
    /// <summary>분류 이름(탭에 보일 이모지) → 그 안의 이모지들</summary>
    private static readonly (string Tab, string[] Emojis)[] categories =
    {
        ("😀", ("😀 😃 😄 😁 😆 😅 🤣 😂 🙂 🙃 😉 😊 😇 🥰 😍 🤩 😘 😗 😚 😙 😋 😛 😜 🤪 😝 🤑 "
            + "🤗 🤭 🫢 🤫 🤔 🫡 🤐 🤨 😐 😑 😶 🫥 😏 😒 🙄 😬 😌 😔 😪 🤤 😴 😷 🤒 🤕 🤢 🤮 🥵 🥶 🥴 😵 🤯 🤠 🥳 "
            + "😎 🤓 🧐 😕 🫤 😟 🙁 😮 😯 😲 😳 🥺 🥹 😦 😧 😨 😰 😥 😢 😭 😱 😖 😣 😞 😓 😩 😫 🥱 😤 😡 😠 🤬 "
            + "😈 👿 💀 👻 👽 🤖 💩 😺 😸 😹 😻 😼 😽 🙀 😿 😾").Split(' ')),
        ("👋", ("👋 🤚 🖐 ✋ 🖖 🫱 🫲 👌 🤌 🤏 ✌ 🤞 🫰 🤟 🤘 🤙 👈 👉 👆 👇 ☝ 🫵 👍 👎 ✊ 👊 "
            + "🤛 🤜 👏 🙌 🫶 👐 🤲 🤝 🙏 ✍ 💅 💪 👀 👁 👄 🫦 🙇 🙋 🙆 🙅 🤷 🤦 💁 🧏").Split(' ')),
        ("🩷", ("❤ 🩷 🧡 💛 💚 💙 🩵 💜 🖤 🩶 🤍 🤎 💔 ❣ 💕 💞 💓 💗 💖 💘 💝 💟 💌 💋 "
            + "✨ ⭐ 🌟 💫 🔥 💯 💢 💥 💦 💨 💤 💬 💭 🎉 🎊 🎈 🎁 🎀 ✅ ❌ ❓ ❗ ⚠ 🆗 🆕").Split(' ')),
        ("🐱", ("🐶 🐱 🐭 🐹 🐰 🦊 🐻 🐼 🐨 🐯 🦁 🐮 🐷 🐸 🐵 🙈 🙉 🙊 🐔 🐧 🐦 🐤 🦆 🦉 "
            + "🐺 🐴 🦄 🐝 🦋 🐌 🐞 🐢 🐍 🐙 🐬 🐳 🐟 🦈 🌸 💮 🌹 🌷 🌻 🌼 🌱 🌿 🍀 🍁 🍂 🌈 ☀ 🌙 ☁ ☔ ❄ ⛄").Split(' ')),
        ("🍰", ("🍎 🍊 🍋 🍌 🍉 🍇 🍓 🍑 🍒 🥝 🍅 🥑 🍞 🥐 🧀 🍳 🥓 🍔 🍟 🍕 🌭 🥪 🌮 🍜 "
            + "🍝 🍣 🍱 🍙 🍚 🍛 🍤 🍩 🍪 🎂 🍰 🧁 🍫 🍬 🍭 🍮 🍯 🍦 ☕ 🍵 🧋 🥤 🍺 🍻 🍷 🥂").Split(' ')),
        ("⚽", ("⚽ 🏀 ⚾ 🎾 🏐 🎮 🕹 🎲 🎯 🎨 🎵 🎶 🎧 🎤 🎹 🎸 📚 📖 ✏ 📝 💻 📱 ⏰ 📅 "
            + "📌 📎 ✂ 🔑 💡 💰 💸 👑 💎 🔔 📢 🏠 🏫 🚗 🚌 ✈ 🚀 ⌛ 💊 🛁 🛏 🎓 🏆 🥇").Split(' ')),
    };

    /// <summary>최근에 고른 것 — 켜져 있는 동안만 기억한다</summary>
    private static readonly List<string> recent = new();
    private const int RecentMax = 24;

    /// <summary>지금까지 쓴 이모지, 많이 쓴 차례로 — 수다 화면이 대화 기록에서 세어 넘겨준다</summary>
    private static Func<List<string>> used = () => new List<string>();

    /// <summary>말풍선 반응에 바로 보이는 것들</summary>
    public static readonly IReadOnlyList<string> Quick = new[] { "❤", "👍", "😂", "😮", "😢", "🙏" };

    private const double Cell = 22;

    /// <summary>그림자가 번질 자리 — 안 비워두면 팝업 창 끝에서 네모나게 잘린다</summary>
    private const double ShadowRoom = 18;

    /// <summary>판의 "많이 쓴" 분류를 채울 곳을 건다</summary>
    public static void SetUsed(Func<List<string>> source) => used = source;

    /// <summary>
    /// anchor 위에 판을 띄운다. 고를 때마다 onPick 에 넘긴다 (혼자 쓰면 글자로 나오는 건 FE0F 를 붙여서).
    /// closeOnPick 이면 하나 고르고 닫히고, 아니면 바깥을 누를 때까지 계속 고른다.
    /// </summary>
    public static FxPopup Show(FrameworkElement anchor, bool closeOnPick, Action<string> onPick)
    {
        FxPopup? popup = null;
        var grid = Css.Add(new FxFlowPane(2, 2), "emoji-grid");
        var scroll = new FxScroll(grid, "emoji-scroll") { FitToWidth = true, Height = 180 };

        void Pick(string emoji)
        {
            var shown = Emoji.Presented(emoji);
            Remember(shown);
            if (closeOnPick)
                popup!.Hide();
            onPick(shown);
        }

        var shelves = new List<(string, IReadOnlyList<string>)>();
        var often = used();
        if (often.Count > 0)
            shelves.Add(("⭐", often));
        if (recent.Count > 0)
            shelves.Add(("🕘", recent.ToList()));
        foreach (var (tab, emojis) in categories)
            shelves.Add((tab, emojis));

        var tabs = new FxToggleGroup();
        var tabRow = new FxHBox(2) { Alignment = Pos.CenterLeft };
        foreach (var (key, emojis) in shelves)
        {
            var tab = new FxToggleButton("", "emoji-tab") { Focusable = false, Group = tabs, AllowDeselect = false, UserData = emojis };
            tab.Graphic = Graphic(key, 16);
            tabRow.Add(tab);
        }
        tabs.Changed += selected =>
        {
            if (selected?.UserData is not IReadOnlyList<string> emojis)
                return;
            grid.Children.Clear();
            foreach (var emoji in emojis)
                grid.Children.Add(CellOf(emoji, Cell, Pick));
            scroll.ScrollToTop();
        };
        if (tabs.Toggles.Count > 0)
            tabs.Toggles[0].IsSelected = true;

        var root = Css.Add(new FxVBox(6, tabRow, scroll), "emoji-picker");
        root.Width = 8 * (Cell + 12) + 24;
        root.Margin = new Thickness(ShadowRoom);
        popup = new FxPopup(root);
        ShowAbove(popup, anchor);
        return popup;
    }

    /// <summary>
    /// 반응 고르기 — 자주 쓰는 몇 개만 한 줄로, 끝의 ⋯ 를 누르면 판 전체가 뜬다.
    /// 자리는 beside 바로 오른쪽 — 높이 가운데를 맞춘다
    /// </summary>
    public static FxPopup Quickly(FrameworkElement anchor, FrameworkElement beside, string? current, Action<string> onPick)
    {
        FxPopup? popup = null;
        var row = Row(Quick, current, 20, picked =>
        {
            popup!.Hide();
            onPick(picked);
        }, () =>
        {
            popup!.Hide();
            Show(anchor, true, onPick);
        });
        Css.Add(row, "emoji-picker");
        row.Margin = new Thickness(ShadowRoom);
        popup = new FxPopup(row);
        var at = ScreenRect(beside);
        popup.Show(anchor, at.Right + 4, at.Top);
        row.Dispatcher.BeginInvoke(() => popup.Move(at.Right + 4, at.Top + at.Height / 2 - row.ActualHeight / 2),
            System.Windows.Threading.DispatcherPriority.Loaded);
        return popup;
    }

    /// <summary>
    /// 반응 고르기 줄 — emojis 를 컬러 그림으로 늘어놓고 끝에 ⋯ (onMore). 지금 단 반응(current)은 칠해 둔다.
    /// size 는 그림 한 변 — 오른쪽 클릭 메뉴에선 다른 메뉴 줄 크기에 맞춰 작게
    /// </summary>
    public static FxHBox Row(IEnumerable<string> emojis, string? current, double size, Action<string> onPick, Action onMore)
    {
        var row = new FxHBox(2) { Alignment = Pos.CenterLeft };
        foreach (var emoji in emojis)
        {
            var cell = CellOf(emoji, size, picked => onPick(Emoji.Presented(picked)));
            if (current != null && Emoji.Presented(emoji) == current)
                Css.Add(cell, "emoji-cell-picked");
            row.Add(cell);
        }
        var more = new FxButton("⋯", "emoji-cell", "emoji-more") { Focusable = false };
        more.Click += onMore;
        row.Add(more);
        return row;
    }

    private static FxButton CellOf(string emoji, double size, Action<string> pick)
    {
        var cell = new FxButton("", "emoji-cell") { Focusable = false };
        cell.Graphic = Graphic(emoji, size);
        cell.Click += () => pick(emoji);
        return cell;
    }

    /// <summary>그림이 있으면 그림, 없으면 글자 그대로</summary>
    private static UIElement Graphic(string emoji, double size)
    {
        if (Emoji.View(Emoji.Presented(emoji), size) is { } view)
            return view;
        var text = new FxLabel(emoji);
        Css.SetInline(text, $"-fx-font-size: {size * 0.8}px;");
        return text;
    }

    private static void Remember(string emoji)
    {
        recent.Remove(emoji);
        recent.Insert(0, emoji);
        if (recent.Count > RecentMax)
            recent.RemoveAt(recent.Count - 1);
    }

    /// <summary>anchor 바로 위에 띄운다 — 판 높이는 뜬 뒤에야 알아서 한 번 더 맞춘다</summary>
    private static void ShowAbove(FxPopup popup, FrameworkElement anchor)
    {
        var at = ScreenRect(anchor);
        popup.Show(anchor, at.Left, at.Top - 4);
        var content = popup.Content;
        content.Dispatcher.BeginInvoke(() => popup.Move(at.Left, at.Top - 4 - content.ActualHeight),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>요소가 화면에서 차지한 자리 (장치 독립 픽셀)</summary>
    public static Rect ScreenRect(FrameworkElement element)
    {
        var source = PresentationSource.FromVisual(element);
        if (source?.CompositionTarget == null)
            return Rect.Empty;
        var from = source.CompositionTarget.TransformFromDevice;
        var a = from.Transform(element.PointToScreen(new Point(0, 0)));
        var b = from.Transform(element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
        return new Rect(a, b);
    }
}
