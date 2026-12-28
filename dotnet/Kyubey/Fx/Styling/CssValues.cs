using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Kyubey.Fx.Styling;

/// <summary>JavaFX CSS 값 → WPF 값</summary>
public static partial class CssValues
{
    private static readonly CultureInfo inv = CultureInfo.InvariantCulture;

    // ── 숫자 ──

    /// <summary>"14px", "14", "1.5em" (em 은 13px 기준), "50%" 는 null</summary>
    public static double? Size(string? text, double em = 13)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var t = text.Trim().ToLowerInvariant();
        double factor = 1;
        if (t.EndsWith("px"))
            t = t[..^2];
        else if (t.EndsWith("em"))
        {
            t = t[..^2];
            factor = em;
        }
        else if (t.EndsWith("pt"))
        {
            t = t[..^2];
            factor = 96.0 / 72;
        }
        else if (t.EndsWith('%'))
            return null;
        return double.TryParse(t, NumberStyles.Float, inv, out var v) ? v * factor : null;
    }

    /// <summary>JavaFX 의 위 오른쪽 아래 왼쪽 → WPF Thickness(왼 위 오른 아래)</summary>
    public static Thickness? Insets(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        // 여러 겹(쉼표)이면 첫 겹만
        var first = CssSheet.SplitTop(text, ',')[0];
        var parts = first.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => Size(p) ?? 0).ToArray();
        return parts.Length switch
        {
            0 => null,
            1 => new Thickness(parts[0]),
            2 => new Thickness(parts[1], parts[0], parts[1], parts[0]),
            3 => new Thickness(parts[1], parts[0], parts[1], parts[2]),
            _ => new Thickness(parts[3], parts[0], parts[1], parts[2]),
        };
    }

    /// <summary>JavaFX 반지름 (위왼 위오 아래오 아래왼) → CornerRadius</summary>
    public static CornerRadius? Radii(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var layers = CssSheet.SplitTop(text, ',');
        var last = layers[^1];
        var parts = last.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => Size(p) ?? 0).ToArray();
        return parts.Length switch
        {
            0 => null,
            1 => new CornerRadius(parts[0]),
            2 => new CornerRadius(parts[0], parts[1], parts[0], parts[1]),
            3 => new CornerRadius(parts[0], parts[1], parts[2], parts[1]),
            _ => new CornerRadius(parts[0], parts[1], parts[2], parts[3]),
        };
    }

    public static FontWeight? Weight(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "bold" or "700" => FontWeights.Bold,
        "bolder" or "800" => FontWeights.ExtraBold,
        "900" or "black" => FontWeights.Black,
        "600" or "semi_bold" => FontWeights.SemiBold,
        "500" or "medium" => FontWeights.Medium,
        "normal" or "400" => FontWeights.Normal,
        "300" or "light" or "lighter" => FontWeights.Light,
        "200" or "extra_light" => FontWeights.ExtraLight,
        "100" or "thin" => FontWeights.Thin,
        _ => null,
    };

    // ── 색 ──

    /// <summary>색 하나. 못 알아들으면 null</summary>
    public static Color? ColorOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var t = text.Trim();
        var lower = t.ToLowerInvariant();

        if (lower.StartsWith("derive("))
        {
            var args = Args(t);
            if (args.Count < 2 || ColorOf(args[0]) is not { } baseColor)
                return null;
            var pct = args[1].Trim().TrimEnd('%');
            return double.TryParse(pct, NumberStyles.Float, inv, out var p) ? Derive(baseColor, p / 100) : baseColor;
        }
        if (lower.StartsWith("rgba(") || lower.StartsWith("rgb("))
        {
            var args = Args(t);
            if (args.Count < 3)
                return null;
            byte Channel(string s)
            {
                s = s.Trim();
                if (s.EndsWith('%'))
                    return (byte)Math.Round(Math.Clamp(double.Parse(s[..^1], inv) / 100, 0, 1) * 255);
                return (byte)Math.Clamp(Math.Round(double.Parse(s, inv)), 0, 255);
            }
            var a = args.Count >= 4 ? Math.Clamp(double.Parse(args[3].Trim(), inv), 0, 1) : 1;
            return System.Windows.Media.Color.FromArgb((byte)Math.Round(a * 255), Channel(args[0]), Channel(args[1]), Channel(args[2]));
        }
        if (lower.StartsWith("hsb(") || lower.StartsWith("hsba("))
        {
            var args = Args(t);
            if (args.Count < 3)
                return null;
            var h = double.Parse(args[0].Trim(), inv);
            var s = double.Parse(args[1].Trim().TrimEnd('%'), inv) / 100;
            var b = double.Parse(args[2].Trim().TrimEnd('%'), inv) / 100;
            var a = args.Count >= 4 ? double.Parse(args[3].Trim(), inv) : 1;
            return FromHsb(h, s, b, a);
        }
        if (lower.StartsWith('#'))
        {
            var hex = lower[1..];
            if (hex.Length is 3 or 4)
                hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber, inv, out var v))
                return null;
            // JavaFX 는 #RRGGBBAA (WPF 는 #AARRGGBB)
            if (hex.Length == 6)
                return System.Windows.Media.Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return System.Windows.Media.Color.FromArgb((byte)v, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8));
        }
        if (lower == "transparent")
            return Colors.Transparent;
        try
        {
            return (Color)ColorConverter.ConvertFromString(t);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>칠할 것 하나 — 색 · linear-gradient · radial-gradient. 여러 겹(쉼표)이면 맨 위 겹</summary>
    public static Brush? Paint(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var t = text.Trim();
        var lower = t.ToLowerInvariant();
        if (lower == "null" || lower == "inherit")
            return null;

        if (!lower.StartsWith("linear-gradient(") && !lower.StartsWith("radial-gradient("))
        {
            var layers = CssSheet.SplitTop(t, ',');
            if (layers.Count > 1)
                return Paint(layers[^1]);
        }

        if (lower.StartsWith("linear-gradient("))
            return Linear(Args(t));
        if (lower.StartsWith("radial-gradient("))
            return Radial(Args(t));
        if (ColorOf(t) is { } c)
            return Frozen(new SolidColorBrush(c));
        return null;
    }

    /// <summary>테두리 색 — 네 변을 따로 줄 수 있다. 첫 번째로 안 투명한 변의 색과, 칠할 변(true)</summary>
    public static (Brush? brush, bool[] sides) BorderPaint(string? text)
    {
        var sides = new[] { true, true, true, true };
        if (string.IsNullOrWhiteSpace(text))
            return (null, sides);
        var layer = CssSheet.SplitTop(text, ',')[^1];
        var parts = SplitSpacesTop(layer);
        if (parts.Count <= 1)
            return (Paint(layer), sides);
        var expanded = parts.Count switch
        {
            2 => new[] { parts[0], parts[1], parts[0], parts[1] },
            3 => new[] { parts[0], parts[1], parts[2], parts[1] },
            _ => new[] { parts[0], parts[1], parts[2], parts[3] },
        };
        Brush? brush = null;
        for (var i = 0; i < 4; i++)
        {
            var c = ColorOf(expanded[i]);
            sides[i] = c is { A: > 0 };
            if (sides[i] && brush == null)
                brush = Frozen(new SolidColorBrush(c!.Value));
        }
        return (brush, sides);
    }

    /// <summary>dropshadow(gaussian, color, radius, spread, x, y) / innershadow(…) — 안쪽 그림자는 못 그려서 건너뛴다</summary>
    public static Effect? Shadow(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var lower = text.Trim().ToLowerInvariant();
        if (!lower.StartsWith("dropshadow("))
            return null;
        var args = Args(text.Trim());
        if (args.Count < 6 || ColorOf(args[1]) is not { } c)
            return null;
        var radius = Size(args[2]) ?? 8;
        var x = Size(args[4]) ?? 0;
        var y = Size(args[5]) ?? 0;
        var effect = new DropShadowEffect
        {
            Color = System.Windows.Media.Color.FromRgb(c.R, c.G, c.B),
            Opacity = c.A / 255.0,
            BlurRadius = radius,
            ShadowDepth = Math.Sqrt(x * x + y * y),
            Direction = x == 0 && y == 0 ? 270 : Math.Atan2(-y, x) * 180 / Math.PI,
            RenderingBias = RenderingBias.Performance,
        };
        effect.Freeze();
        return effect;
    }

    // ── 안쪽 ──

    /// <summary>"name(a, b, c)" 의 a b c (괄호 안 쉼표는 안 끊는다)</summary>
    public static List<string> Args(string call)
    {
        var open = call.IndexOf('(');
        var close = call.LastIndexOf(')');
        if (open < 0 || close <= open)
            return new List<string>();
        return CssSheet.SplitTop(call[(open + 1)..close], ',').Select(a => a.Trim()).ToList();
    }

    private static List<string> SplitSpacesTop(string text)
    {
        var list = new List<string>();
        var depth = 0;
        var start = 0;
        text = text.Trim();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '(')
                depth++;
            else if (text[i] == ')')
                depth--;
            else if (text[i] == ' ' && depth == 0)
            {
                if (i > start)
                    list.Add(text[start..i]);
                start = i + 1;
            }
        }
        if (start < text.Length)
            list.Add(text[start..]);
        return list;
    }

    [GeneratedRegex(@"^(.*?)\s+(-?[\d.]+)%$")]
    private static partial Regex StopPattern();

    private static List<(Color color, double? at)> Stops(IEnumerable<string> args)
    {
        var stops = new List<(Color, double?)>();
        foreach (var arg in args)
        {
            var m = StopPattern().Match(arg);
            var colorText = m.Success ? m.Groups[1].Value : arg;
            double? at = m.Success ? double.Parse(m.Groups[2].Value, inv) / 100 : null;
            if (ColorOf(colorText) is { } c)
                stops.Add((c, at));
        }
        // 자리를 안 적은 칸은 앞뒤 사이를 고르게 나눈다
        for (var i = 0; i < stops.Count; i++)
        {
            if (stops[i].Item2 != null)
                continue;
            if (i == 0)
                stops[i] = (stops[i].Item1, 0);
            else if (i == stops.Count - 1)
                stops[i] = (stops[i].Item1, 1);
            else
            {
                var prev = stops[i - 1].Item2 ?? 0;
                var next = i + 1;
                while (next < stops.Count && stops[next].Item2 == null)
                    next++;
                var nextAt = next < stops.Count ? stops[next].Item2 ?? 1 : 1;
                stops[i] = (stops[i].Item1, prev + (nextAt - prev) / (next - i + 1));
            }
        }
        return stops;
    }

    private static Brush? Linear(List<string> args)
    {
        if (args.Count == 0)
            return null;
        var start = new Point(0, 0);
        var end = new Point(0, 1);
        var colorArgs = args;
        var first = args[0].ToLowerInvariant();
        if (first.StartsWith("to "))
        {
            var dir = first[3..];
            var right = dir.Contains("right");
            var left = dir.Contains("left");
            var bottom = dir.Contains("bottom");
            var top = dir.Contains("top");
            start = new Point(right ? 0 : left ? 1 : 0, bottom ? 0 : top ? 1 : 0);
            end = new Point(right ? 1 : left ? 0 : 0, bottom ? 1 : top ? 0 : 0);
            if (!right && !left)
                start.X = end.X = 0;
            if (!bottom && !top)
                start.Y = end.Y = 0;
            colorArgs = args.Skip(1).ToList();
        }
        else if (first.StartsWith("from "))
        {
            colorArgs = args.Skip(1).ToList();
        }
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (color, at) in Stops(colorArgs))
            brush.GradientStops.Add(new GradientStop(color, at ?? 0));
        return Frozen(brush);
    }

    private static Brush? Radial(List<string> args)
    {
        var brush = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
        var colorArgs = new List<string>();
        foreach (var arg in args)
        {
            var lower = arg.ToLowerInvariant();
            if (lower.StartsWith("center "))
            {
                var p = lower[7..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 2)
                {
                    var x = double.Parse(p[0].TrimEnd('%'), inv) / 100;
                    var y = double.Parse(p[1].TrimEnd('%'), inv) / 100;
                    brush.Center = brush.GradientOrigin = new Point(x, y);
                }
            }
            else if (lower.StartsWith("radius "))
            {
                var r = double.Parse(lower[7..].Trim().TrimEnd('%'), inv) / 100;
                brush.RadiusX = brush.RadiusY = r;
            }
            else if (lower.StartsWith("focus-angle") || lower.StartsWith("focus-distance") || lower is "reflect" or "repeat")
            {
            }
            else
                colorArgs.Add(arg);
        }
        foreach (var (color, at) in Stops(colorArgs))
            brush.GradientStops.Add(new GradientStop(color, at ?? 0));
        return Frozen(brush);
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    // ── derive (JavaFX com.sun.javafx.util.Utils.deriveColor 그대로) ──

    public static Color Derive(Color c, double brightness)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var baseBrightness = Math.Sqrt(r * r * .241 + g * g * .691 + b * b * .068);
        var calc = brightness;
        if (brightness > 0)
        {
            if (baseBrightness > 0.85) calc *= 1.6;
            else if (baseBrightness > 0.6) { }
            else if (baseBrightness > 0.5) calc *= 0.9;
            else if (baseBrightness > 0.4) calc *= 0.8;
            else if (baseBrightness > 0.3) calc *= 0.7;
            else calc *= 0.6;
        }
        else if (baseBrightness < 0.2)
        {
            calc *= 0.6;
        }
        calc = Math.Clamp(calc, -1, 1);

        var (h, s, v) = ToHsb(r, g, b);
        if (calc > 0)
        {
            s *= 1 - calc;
            v += (1 - v) * calc;
        }
        else
        {
            v *= calc + 1;
        }
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        return FromHsb(Math.Floor(h), s, v, c.A / 255.0);
    }

    public static (double h, double s, double v) ToHsb(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var v = max;
        var s = max == 0 ? 0 : (max - min) / max;
        double h = 0;
        if (s != 0)
        {
            var rc = (max - r) / (max - min);
            var gc = (max - g) / (max - min);
            var bc = (max - b) / (max - min);
            if (r == max) h = bc - gc;
            else if (g == max) h = 2.0 + rc - bc;
            else h = 4.0 + gc - rc;
            h /= 6.0;
            if (h < 0) h += 1.0;
        }
        return (h * 360, s, v);
    }

    public static Color FromHsb(double hue, double saturation, double brightness, double opacity)
    {
        var h = ((hue % 360) + 360) % 360 / 360;
        double r = brightness, g = brightness, b = brightness;
        if (saturation != 0)
        {
            var hh = (h - Math.Floor(h)) * 6.0;
            var f = hh - Math.Floor(hh);
            var p = brightness * (1.0 - saturation);
            var q = brightness * (1.0 - saturation * f);
            var t = brightness * (1.0 - saturation * (1.0 - f));
            switch ((int)hh)
            {
                case 0: r = brightness; g = t; b = p; break;
                case 1: r = q; g = brightness; b = p; break;
                case 2: r = p; g = brightness; b = t; break;
                case 3: r = p; g = q; b = brightness; break;
                case 4: r = t; g = p; b = brightness; break;
                default: r = brightness; g = p; b = q; break;
            }
        }
        return System.Windows.Media.Color.FromArgb(
            (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255),
            (byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }
}
