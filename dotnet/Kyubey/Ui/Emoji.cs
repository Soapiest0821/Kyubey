using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kyubey.Core;
using Kyubey.Fx;

namespace Kyubey.Ui;

/// <summary>
/// 이모지를 그림(Noto Emoji PNG)으로 바꿔 그리는 곳 (Java 판 Emoji 그대로).
/// 글을 글자 덩어리(grapheme)로 잘라서, 그림이 있는 이모지만 src\main\resources\emoji\emoji_uXXXX.png 로 갈아 끼운다.
/// 그림 이름은 Noto 규칙 — 코드포인트를 소문자 16진수로 _ 로 잇고, FE0F 는 뺀다.
/// </summary>
public static class Emoji
{
    private const int Vs16 = 0xFE0F;
    private const int Keycap = 0x20E3;

    private static readonly Dictionary<string, BitmapImage?> cache = new();

    private static string Dir => Path.Combine(Paths.Resources, "emoji");

    /// <summary>글 한 조각 — 이모지면 Image 가 있고, 보통 글이면 null</summary>
    public sealed record Piece(string Text, BitmapImage? Image);

    public static List<Piece> Split(string text)
    {
        var output = new List<Piece>();
        var plain = new StringBuilder();
        var it = StringInfo.GetTextElementEnumerator(text);
        while (it.MoveNext())
        {
            var g = (string)it.Current;
            var image = ImageOf(g);
            if (image == null)
            {
                plain.Append(g);
                continue;
            }
            if (plain.Length > 0)
            {
                output.Add(new Piece(plain.ToString(), null));
                plain.Clear();
            }
            output.Add(new Piece(g, image));
        }
        if (plain.Length > 0)
            output.Add(new Piece(plain.ToString(), null));
        return output;
    }

    /// <summary>이모지 하나의 그림. 이모지가 아니거나 그림이 없으면 null</summary>
    public static BitmapImage? ImageOf(string? grapheme)
    {
        if (string.IsNullOrEmpty(grapheme) || !LooksLikeEmoji(grapheme))
            return null;
        var key = Key(grapheme);
        if (cache.TryGetValue(key, out var hit))
            return hit;
        var path = Path.Combine(Dir, "emoji_u" + key + ".png");
        var image = File.Exists(path) ? FxImages.Load(path) : null;
        cache[key] = image;
        return image;
    }

    /// <summary>이모지 하나를 size 크기 그림으로. 그림이 없으면 null — 그땐 글자로 쓰면 된다</summary>
    public static Image? View(string? grapheme, double size)
    {
        var image = ImageOf(grapheme?.Trim());
        return image == null ? null : View(image, size);
    }

    public static Image View(ImageSource image, double size) => FxImages.View(image, size, size);

    /// <summary>혼자 쓰면 글자로 나오는 이모지(❤ ✌ ☺ …)엔 FE0F 를 붙인다</summary>
    public static string Presented(string emoji)
    {
        var runes = emoji.EnumerateRunes().ToList();
        if (runes.Count == 1 && !IsEmojiPresentation(runes[0].Value))
            return emoji + char.ConvertFromUtf32(Vs16);
        return emoji;
    }

    /// <summary>
    /// 그림으로 바꿀 만한 덩어리인지. 숫자 · # · © 처럼 평소엔 글자인 것들은 FE0F 나 키캡이 붙어야 이모지로 친다.
    /// 기호 · 딩뱃 칸(2600 ~ 27BF)은 FE0F 없이 와도 이모지로 친다 (그림이 없으면 어차피 글자로 남는다).
    /// </summary>
    private static bool LooksLikeEmoji(string g) =>
        g.EnumerateRunes().Any(r => r.Value == Vs16 || r.Value == Keycap || IsEmojiPresentation(r.Value)
            || (r.Value >= 0x2600 && r.Value <= 0x27BF));

    /// <summary>Unicode Emoji_Presentation (Java 의 Character.isEmojiPresentation) 를 칸으로 어림한다</summary>
    public static bool IsEmojiPresentation(int cp) =>
        (cp >= 0x1F000 && cp <= 0x1FAFF && cp is not (>= 0x1F100 and <= 0x1F1E5))
        || (cp >= 0x1F1E6 && cp <= 0x1F1FF)
        || cp is 0x231A or 0x231B or 0x23F0 or 0x23F3 or 0x25FD or 0x25FE or 0x2614 or 0x2615 or 0x267F or 0x2693
            or 0x26A1 or 0x26AA or 0x26AB or 0x26BD or 0x26BE or 0x26C4 or 0x26C5 or 0x26CE or 0x26D4 or 0x26EA
            or 0x26F2 or 0x26F3 or 0x26F5 or 0x26FA or 0x26FD or 0x2705 or 0x270A or 0x270B or 0x2728 or 0x274C
            or 0x274E or 0x2757 or 0x27B0 or 0x27BF or 0x2B1B or 0x2B1C or 0x2B50 or 0x2B55
        || (cp >= 0x23E9 && cp <= 0x23EC)
        || (cp >= 0x2648 && cp <= 0x2653)
        || (cp >= 0x2753 && cp <= 0x2755)
        || (cp >= 0x2795 && cp <= 0x2797);

    private static string Key(string g) =>
        string.Join("_", g.EnumerateRunes().Where(r => r.Value != Vs16).Select(r => r.Value.ToString("x4")));
}
