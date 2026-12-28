using System.IO;
using System.Windows.Media;
using Kyubey.Core;

namespace Kyubey.Fx;

/// <summary>
/// CSS 의 -fx-font-family 목록 → WPF FontFamily.
/// "Pretendard" 는 설치된 글꼴이 아니라 src\main\resources\style\fonts 의 파일이라 그 자리를 짚어 준다.
/// 설정에서 Pretendard 를 껐으면 목록에서 빼서 뒤의 글꼴로 내려간다 (Java 판 withFont).
/// 끝에 늘 이모지 글꼴을 붙인다 — 글꼴에 없는 글자(이모지)가 네모로 안 나오게.
/// </summary>
public static class FxFonts
{
    public static bool UsePretendard { get; set; } = true;

    private static readonly Dictionary<string, FontFamily> cache = new();

    private static string FontDir => Path.Combine(Paths.Resources, "style", "fonts");

    private static bool PretendardThere => File.Exists(Path.Combine(FontDir, "Pretendard-Regular.otf"));

    /// <summary>위젯 전체의 기본 글꼴 (style.css 의 * 규칙)</summary>
    public static FontFamily Default => Family("\"Pretendard\", \"Malgun Gothic\", sans-serif");

    public static FontFamily Family(string cssList)
    {
        var key = cssList + "|" + UsePretendard;
        if (cache.TryGetValue(key, out var hit))
            return hit;

        var names = new List<string>();
        var pretendard = false;
        foreach (var raw in cssList.Split(','))
        {
            var name = raw.Trim().Trim('"', '\'');
            if (name.Length == 0)
                continue;
            switch (name.ToLowerInvariant())
            {
                case "pretendard":
                    if (UsePretendard && PretendardThere)
                    {
                        names.Add("./#Pretendard");
                        pretendard = true;
                    }
                    break;
                case "sans-serif":
                case "system":
                    names.Add("Malgun Gothic");
                    break;
                case "monospace":
                    names.Add("Consolas");
                    break;
                case "serif":
                    names.Add("Batang");
                    break;
                default:
                    names.Add(name);
                    break;
            }
        }
        if (names.Count == 0)
            names.Add("Malgun Gothic");
        if (!names.Contains("Segoe UI Emoji"))
            names.Add("Segoe UI Emoji");
        if (!names.Contains("Malgun Gothic"))
            names.Add("Malgun Gothic");

        var joined = string.Join(", ", names.Distinct());
        var family = pretendard
            ? new FontFamily(new Uri(FontDir + Path.DirectorySeparatorChar), joined)
            : new FontFamily(joined);
        cache[key] = family;
        return family;
    }
}
