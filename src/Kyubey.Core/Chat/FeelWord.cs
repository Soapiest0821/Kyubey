using System.Text.RegularExpressions;

namespace Kyubey.Chat;

/// <summary>
/// 상대와 나 사이의 마음 얘기인지 가린다 — "너 좋아", "나 좋아해?", "사랑해", "호감도 몇이야".
/// "커피 좋아", "그거 좋아", "좋아 그러자" 처럼 딴 게 좋다거나 맞장구치는 말은 안 친다.
/// </summary>
internal static partial class FeelWord
{
    private const string Much = @"(?:(?:정말|진짜|너무|제일|엄청|참|많이|아주|가장|되게|완전|더|아직도?|계속)[\s,~!.…]*)*";
    private const string Gap = @"[\s,~!.…]*";

    /// <summary>"좋아하는 음식", "좋아 보여", "좋아졌어" 는 뺀다</summary>
    private const string Like = @"좋(?:아(?!하는(?!\s*구나)|\s*보[이여]|지는|졌)|다|네|았|음)";

    [GeneratedRegex(@"호감도|사랑(?!니|방)"
        + @"|(?<![가-힣])(?:너|넌|널|네가|니가|당신)(?:쨩|짱|양|야)?(?:를|가|는|도|만|랑|을|이|은)?" + Gap + Much + Like
        + @"|(?<![가-힣])(?:나|날|저|절)(?:를|도|만)?\s*" + Much + @"좋아\s*(?:해|하(?!는(?!\s*구나)))"
        + @"|(?<![가-힣])(?:내가|제가)\s*" + Much + @"좋아요?\s*\?"
        + @"|(?:^|\]\s)\s*" + Much + @"좋아해요?[^\w?？]*[?？]?\s*$", RegexOptions.Multiline)]
    private static partial Regex Feeling();

    /// <summary>names 는 상대를 부르는 이름들 — "너" 로 바꿔 놓고 본다</summary>
    public static bool Is(string text, params string[] names)
    {
        foreach (var name in names)
            if (!string.IsNullOrWhiteSpace(name))
                text = text.Replace(name.Trim(), "너");
        return Feeling().IsMatch(text);
    }
}
