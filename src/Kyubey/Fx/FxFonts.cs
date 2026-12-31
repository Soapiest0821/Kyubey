using System.IO;
using System.Windows.Media;
using Kyubey.Core;

namespace Kyubey.Fx;

/// <summary>
/// CSS 의 -fx-font-family 목록 → WPF FontFamily.
/// "Pretendard" 는 설치된 글꼴이 아니라 exe 옆 Assets\style\fonts 의 파일이라 그 자리를 짚어 준다.
/// 설정에서 Pretendard 를 껐으면 목록에서 빼서 뒤의 글꼴로 내려간다 (Java 판 withFont).
/// 끝에 늘 이모지 글꼴을 붙인다 — 글꼴에 없는 글자(이모지)가 네모로 안 나오게.
/// </summary>
public static class FxFonts
{
    public static bool UsePretendard { get; set; } = true;

    private static readonly Dictionary<string, FontFamily> cache = new();

    private static readonly Lazy<string> fontDir = new(() => PrivateCopy(Path.Combine(Paths.Assets, "style", "fonts")));

    private static string FontDir => fontDir.Value;

    /// <summary>
    /// 글꼴을 %LOCALAPPDATA% 밑 사본에서 읽는다. 켜져 있는 동안 빌드가 Assets 의 글꼴을 덮어쓰면 DirectWrite 가
    /// 그 글꼴을 못 찾는다며 글자를 잴 때마다 예외를 던져서, 글자가 안 뜨고 렉이 걸린다.
    /// 폴더 이름에 크기 · 고친 때를 넣어, 글꼴이 바뀌면 새 폴더를 쓴다. 사본을 못 만들면 원래 자리 그대로
    /// </summary>
    private static string PrivateCopy(string source)
    {
        try
        {
            var files = new DirectoryInfo(source).GetFiles("*.otf");
            if (files.Length == 0)
                return source;
            var stamp = $"{files.Sum(f => f.Length):x}-{files.Max(f => f.LastWriteTimeUtc.Ticks):x}";
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name, "fonts");
            var target = Path.Combine(root, stamp);
            if (Directory.Exists(target))
                return target;
            // 다 옮긴 뒤에 이름을 바꾼다 — 중간에 꺼져도 반쪽짜리를 안 쓰게
            var making = Path.Combine(root, stamp + "." + Environment.ProcessId + ".tmp");
            Directory.CreateDirectory(making);
            foreach (var file in files)
                file.CopyTo(Path.Combine(making, file.Name), true);
            Directory.Move(making, target);
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine("[fonts] 글꼴 사본을 못 만들었어: " + e.Message);
            return source;
        }
    }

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
