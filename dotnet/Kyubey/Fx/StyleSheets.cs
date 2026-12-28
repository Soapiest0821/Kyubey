using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Kyubey.Core;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Fx;

/// <summary>
/// Java 판 style.css 를 그대로 읽어 시트를 굽는 곳 (SettingsDialog.applyStyle · styleUrl).
///
/// 위젯 창은 테마 + 투명도 배율(rgba 알파를 곱한 것), 다른 창들은 테마만 입힌다.
/// 설정에서 테마 · 투명도를 바꾸면 <see cref="Refresh"/> 로 열린 창 전부를 새 시트로 갈아 끼운다.
/// </summary>
public static partial class StyleSheets
{
    [GeneratedRegex(@"rgba\(\s*([^,()]+),\s*([^,()]+),\s*([^,()]+),\s*([0-9.]+)\s*\)")]
    private static partial Regex Rgba();

    private static string? source;
    private static readonly Dictionary<string, CssSheet> cache = new();

    /// <summary>지금 걸린 색 테마 (style.css 밖에 박힌 색도 이걸 따라간다 — Theme.Swap)</summary>
    public static Theme Theme { get; private set; } = Theme.Default;

    public static double Opacity { get; private set; } = Settings.DefaultOpacity;

    /// <summary>위젯이 아닌 창들의 시트 (테마만)</summary>
    public static CssSheet Dialog => Build(Theme, 1.0);

    /// <summary>위젯 창 시트 (테마 + 투명도)</summary>
    public static CssSheet Widget => Build(Theme, Opacity);

    /// <summary>설정에서 읽어 들인다 (켤 때 한 번 · 설정을 저장했을 때)</summary>
    public static void Load(Settings settings)
    {
        Theme = Theme.Of(settings.WidgetTheme);
        Opacity = settings.WidgetOpacity;
        FxFonts.UsePretendard = settings.UsePretendard;
    }

    /// <summary>설정 창에서 고르는 동안 비춰 보기 · 원래대로 돌리기</summary>
    public static void Preview(Theme theme, double opacity)
    {
        Theme = theme;
        Opacity = opacity;
        Refresh();
    }

    /// <summary>열린 창마다 맞는 시트를 다시 건다</summary>
    public static void Refresh()
    {
        foreach (Window w in Application.Current.Windows)
        {
            if (w is FxStage stage)
                stage.ApplySheet();
        }
    }

    public static CssSheet Build(Theme theme, double opacity)
    {
        var key = theme.Id + "|" + opacity.ToString("0.000", CultureInfo.InvariantCulture) + "|" + FxFonts.UsePretendard;
        if (cache.TryGetValue(key, out var hit))
            return hit;
        var css = ScaleAlpha(theme.Apply(Source()), opacity);
        var sheet = CssSheet.Parse(css);
        cache[key] = sheet;
        return sheet;
    }

    private static string Source()
    {
        if (source != null)
            return source;
        var path = Path.Combine(Paths.Resources, "style", "style.css");
        try
        {
            source = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (IOException)
        {
            source = "";
        }
        return source;
    }

    /// <summary>Java 판 scaleAlpha — 1 아래는 알파에 곱하고, 1 위는 1 쪽으로 끌어올려 MaxOpacity 에서 불투명</summary>
    public static string ScaleAlpha(string css, double factor)
    {
        if (Math.Abs(factor - 1.0) <= 1e-6)
            return css;
        return Rgba().Replace(css, m =>
        {
            var alpha = double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            alpha = factor < 1.0 ? alpha * factor : alpha + (1.0 - alpha) * (factor - 1.0) / (Settings.MaxOpacity - 1.0);
            alpha = Math.Min(1.0, alpha);
            return string.Format(CultureInfo.InvariantCulture, "rgba({0}, {1}, {2}, {3:0.000})",
                m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim(), m.Groups[3].Value.Trim(), alpha);
        });
    }

    /// <summary>코드에 박힌 핑크(인라인 스타일 · 그리는 색)를 지금 테마 색으로</summary>
    public static string Swap(string text) => Theme.Swap(text);
}
