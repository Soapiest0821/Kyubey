using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Kyubey.Fx.Styling;

/// <summary>스타일을 직접 받겠다는 요소 — 받은 값 중 자기 몫을 알아서 입힌다 (안쪽 글자 같은 것)</summary>
public interface ICssTarget
{
    /// <summary>CSS 가 정한 값들. 일반 항목(바탕 · 테두리 · 글꼴…)은 이미 입혀진 뒤에 불린다</summary>
    void ApplyCss(CssStyle style);
}

/// <summary>한 요소에 걸린 최종 값들 (속성 이름 → 글자)</summary>
public sealed class CssStyle
{
    private readonly Dictionary<string, string> values;

    public CssStyle(Dictionary<string, string> values) => this.values = values;

    public static readonly CssStyle Empty = new(new Dictionary<string, string>());

    public string? this[string name] => values.TryGetValue(name, out var v) ? v : null;

    public bool Has(string name) => values.ContainsKey(name);

    public IReadOnlyDictionary<string, string> All => values;
}

/// <summary>
/// WPF 요소에 JavaFX 처럼 스타일 클래스를 붙인다: <c>Css.Add(label, "dialog-label")</c>.
///
/// 시트는 창에 한 장 걸고(<see cref="SheetProperty"/>, 상속됨) 요소마다 클래스 · 상태로 규칙을 맞춰 값을 입힌다.
/// 상태(:hover :focused :disabled 와, 코드가 켜는 :selected 같은 것)가 바뀌면 다시 칠한다.
/// JavaFX 처럼 CSS 가 코드로 넣은 값보다 이긴다 — 대신 규칙이 빠지면 코드가 넣었던 값으로 되돌린다.
/// </summary>
public static class Css
{
    // ── 붙이는 것들 ──

    public static readonly DependencyProperty SheetProperty = DependencyProperty.RegisterAttached(
        "Sheet", typeof(CssSheet), typeof(Css),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, (d, _) => Restyle(d)));

    public static void SetSheet(DependencyObject d, CssSheet? sheet) => d.SetValue(SheetProperty, sheet);
    public static CssSheet? GetSheet(DependencyObject d) => (CssSheet?)d.GetValue(SheetProperty);

    /// <summary>둥근 모서리 — 템플릿 안 Border 가 이걸 본다 (TextBox 처럼 CornerRadius 가 없는 컨트롤 몫)</summary>
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.RegisterAttached(
        "CornerRadius", typeof(CornerRadius), typeof(Css), new FrameworkPropertyMetadata(new CornerRadius()));

    public static void SetCornerRadius(DependencyObject d, CornerRadius v) => d.SetValue(CornerRadiusProperty, v);
    public static CornerRadius GetCornerRadius(DependencyObject d) => (CornerRadius)d.GetValue(CornerRadiusProperty);

    private sealed class State
    {
        public readonly List<string> Classes = new();
        public readonly HashSet<string> Pseudo = new();
        public string? Inline;
        public bool Hooked;
        /// <summary>CSS 가 손대기 전 코드가 넣어둔 값 (되돌릴 때)</summary>
        public readonly Dictionary<DependencyProperty, object> Base = new();
        public readonly HashSet<DependencyProperty> Applied = new();
        public CssStyle Style = CssStyle.Empty;
    }

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(State), typeof(Css), new PropertyMetadata(null));

    private static State StateOf(FrameworkElement e)
    {
        if (e.GetValue(StateProperty) is State s)
            return s;
        s = new State();
        e.SetValue(StateProperty, s);
        return s;
    }

    private static State? PeekState(DependencyObject e) => e.GetValue(StateProperty) as State;

    // ── 클래스 ──

    public static T Add<T>(T element, params string[] classes) where T : FrameworkElement
    {
        var s = StateOf(element);
        var changed = false;
        foreach (var c in classes)
        {
            if (!s.Classes.Contains(c))
            {
                s.Classes.Add(c);
                changed = true;
            }
        }
        Hook(element, s);
        if (changed)
            RestyleTree(element);
        return element;
    }

    public static void Remove(FrameworkElement element, params string[] classes)
    {
        var s = StateOf(element);
        if (classes.Aggregate(false, (any, c) => s.Classes.Remove(c) | any))
            RestyleTree(element);
    }

    /// <summary>on 이면 붙이고 아니면 뗀다</summary>
    public static void Toggle(FrameworkElement element, string cls, bool on)
    {
        if (on)
            Add(element, cls);
        else
            Remove(element, cls);
    }

    public static bool Has(FrameworkElement element, string cls) => PeekState(element)?.Classes.Contains(cls) == true;

    public static IReadOnlyList<string> Classes(FrameworkElement element) => PeekState(element)?.Classes ?? (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>코드가 켜고 끄는 상태 (:selected :filled :showing …)</summary>
    public static void SetPseudo(FrameworkElement element, string pseudo, bool on)
    {
        var s = StateOf(element);
        if (on ? s.Pseudo.Add(pseudo) : s.Pseudo.Remove(pseudo))
        {
            Hook(element, s);
            RestyleTree(element);
        }
    }

    public static bool GetPseudo(FrameworkElement element, string pseudo) => PeekState(element)?.Pseudo.Contains(pseudo) == true;

    /// <summary>setStyle — 시트보다 이긴다</summary>
    public static void SetInline(FrameworkElement element, string? style)
    {
        var s = StateOf(element);
        s.Inline = string.IsNullOrWhiteSpace(style) ? null : style;
        Hook(element, s);
        RestyleTree(element);
    }

    public static string? GetInline(FrameworkElement element) => PeekState(element)?.Inline;

    /// <summary>마지막으로 입힌 값 (요소가 직접 읽어 쓸 때)</summary>
    public static CssStyle StyleOf(FrameworkElement element) => PeekState(element)?.Style ?? CssStyle.Empty;

    private static void Hook(FrameworkElement e, State s)
    {
        if (s.Hooked)
            return;
        s.Hooked = true;
        e.Loaded += (_, _) => Restyle(e);
        e.MouseEnter += (_, _) => StateChanged(e);
        e.MouseLeave += (_, _) => StateChanged(e);
        e.IsKeyboardFocusWithinChanged += (_, _) => StateChanged(e);
        e.IsEnabledChanged += (_, _) => StateChanged(e);
    }

    private static void StateChanged(FrameworkElement e)
    {
        var sheet = GetSheet(e);
        if (sheet == null)
            return;
        var s = PeekState(e);
        if (s != null && s.Classes.Any(sheet.AncestorStateClasses.Contains))
            RestyleTree(e);
        else
            Restyle(e);
    }

    // ── 칠하기 ──

    /// <summary>요소와 그 밑 전부를 다시 칠한다</summary>
    public static void RestyleTree(DependencyObject root)
    {
        Restyle(root);
        if (root is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            var count = VisualTreeHelper.GetChildrenCount(root);
            if (count > 0)
            {
                for (var i = 0; i < count; i++)
                    RestyleTree(VisualTreeHelper.GetChild(root, i));
                return;
            }
        }
        // 아직 안 그려진 것 · 팝업 속은 논리 트리로
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d)
                RestyleTree(d);
        }
    }

    public static void Restyle(DependencyObject d)
    {
        if (d is not FrameworkElement e || PeekState(e) is not { } s)
            return;
        var sheet = GetSheet(e);
        var values = new Dictionary<string, string>();
        if (sheet != null)
        {
            var matched = new List<CssSheet.Rule>();
            foreach (var rule in sheet.Candidates(s.Classes))
            {
                if (Matches(e, rule.Selector))
                    matched.Add(rule);
            }
            foreach (var rule in matched.Distinct().OrderBy(r => r.Selector.Specificity).ThenBy(r => r.Order))
            {
                foreach (var (name, value) in rule.Declarations)
                    values[name] = value;
            }
        }
        if (s.Inline != null)
        {
            foreach (var (name, value) in CssSheet.ParseDeclarations(s.Inline))
                values[name] = value;
        }
        s.Style = new CssStyle(values);
        Apply(e, s);
    }

    /// <summary>
    /// parent 밑에 이 클래스들을 단 요소가 있다면 받을 값 — 글자 조각(Run)처럼 요소가 아닌 것 · 스크롤 판 안쪽(.viewport) 몫.
    /// 상태(:hover 같은 것)는 없는 것으로 친다
    /// </summary>
    public static CssStyle Resolve(FrameworkElement parent, params string[] classes)
    {
        var sheet = GetSheet(parent);
        var values = new Dictionary<string, string>();
        if (sheet == null)
            return new CssStyle(values);
        var matched = new List<CssSheet.Rule>();
        foreach (var rule in sheet.Candidates(classes))
        {
            var last = rule.Selector.Parts[0];
            if (last.Pseudos.Length > 0 || !last.Classes.All(classes.Contains))
                continue;
            if (MatchesAncestors(parent, rule.Selector, fromSelf: true))
                matched.Add(rule);
        }
        foreach (var rule in matched.Distinct().OrderBy(r => r.Selector.Specificity).ThenBy(r => r.Order))
        {
            foreach (var (name, value) in rule.Declarations)
                values[name] = value;
        }
        return new CssStyle(values);
    }

    private static bool Matches(FrameworkElement e, CssSheet.Selector selector)
    {
        if (!MatchesCompound(e, selector.Parts[0]))
            return false;
        return MatchesAncestors(e, selector, fromSelf: false);
    }

    /// <summary>셀렉터 앞쪽(조상 자리)을 맞춘다. fromSelf 면 e 자신이 첫 조상 자리 (Resolve 몫)</summary>
    private static bool MatchesAncestors(FrameworkElement e, CssSheet.Selector selector, bool fromSelf)
    {
        DependencyObject? at = e;
        for (var p = 1; p < selector.Parts.Length; p++)
        {
            var part = selector.Parts[p];
            var combinator = selector.Combinators[p - 1];
            var self = fromSelf && p == 1 && PeekState(e) is { Classes.Count: > 0 } ? e : null;
            if (combinator == '>')
            {
                var parent = self ?? StyledParent(at!);
                if (parent == null || !MatchesCompound(parent, part))
                    return false;
                at = parent;
            }
            else
            {
                var found = false;
                for (var anc = self ?? StyledParent(at!); anc != null; anc = StyledParent(anc))
                {
                    if (MatchesCompound(anc, part))
                    {
                        at = anc;
                        found = true;
                        break;
                    }
                }
                if (!found)
                    return false;
            }
        }
        return true;
    }

    private static bool MatchesCompound(FrameworkElement e, CssSheet.Compound compound)
    {
        var s = PeekState(e);
        if (s == null)
            return false;
        foreach (var c in compound.Classes)
        {
            if (!s.Classes.Contains(c))
                return false;
        }
        foreach (var p in compound.Pseudos)
        {
            if (!HasState(e, s, p))
                return false;
        }
        return true;
    }

    private static bool HasState(FrameworkElement e, State s, string pseudo) => pseudo switch
    {
        "hover" => e.IsMouseOver,
        "focused" => s.Pseudo.Contains("focused") || (e.Focusable && e.IsKeyboardFocusWithin),
        "focus-within" => e.IsKeyboardFocusWithin,
        "disabled" => !e.IsEnabled,
        _ => s.Pseudo.Contains(pseudo),
    };

    /// <summary>클래스가 붙은 가장 가까운 윗 요소 (JavaFX 의 부모 노드 몫)</summary>
    private static FrameworkElement? StyledParent(DependencyObject d)
    {
        for (var p = Parent(d); p != null; p = Parent(p))
        {
            if (p is FrameworkElement fe && PeekState(fe) is { Classes.Count: > 0 })
                return fe;
        }
        return null;
    }

    /// <summary>팝업 속 판처럼 화면 트리가 끊긴 요소의 CSS 부모 (JavaFX 는 콤보 · 메뉴 팝업도 띄운 노드의 자식으로 친다)</summary>
    public static readonly DependencyProperty ParentProperty = DependencyProperty.RegisterAttached(
        "Parent", typeof(FrameworkElement), typeof(Css), new PropertyMetadata(null));

    public static void SetParent(DependencyObject d, FrameworkElement? parent) => d.SetValue(ParentProperty, parent);

    private static DependencyObject? Parent(DependencyObject d)
    {
        if (d.GetValue(ParentProperty) is FrameworkElement forced)
            return forced;
        DependencyObject? p = null;
        if (d is Visual or System.Windows.Media.Media3D.Visual3D)
            p = VisualTreeHelper.GetParent(d);
        p ??= LogicalTreeHelper.GetParent(d);
        if (p == null && d is FrameworkElement fe)
            p = fe.TemplatedParent ?? fe.Parent;
        return p;
    }

    // ── 값 입히기 ──

    private static void Apply(FrameworkElement e, State s)
    {
        var style = s.Style;
        var wanted = new Dictionary<DependencyProperty, object>();

        var background = style["-fx-background-color"] ?? style["-fx-background"];
        var paint = background == null ? null : CssValues.Paint(background);
        var padding = CssValues.Insets(style["-fx-padding"]);
        var (borderBrush, sides) = CssValues.BorderPaint(style["-fx-border-color"]);
        var borderWidth = CssValues.Insets(style["-fx-border-width"]);
        var radius = CssValues.Radii(style["-fx-background-radius"] ?? style["-fx-border-radius"]);
        var textFill = CssValues.Paint(style["-fx-text-fill"]);

        switch (e)
        {
            case Border b:
                if (background != null) wanted[Border.BackgroundProperty] = (object?)paint ?? Brushes.Transparent;
                if (padding is { } bp) wanted[Border.PaddingProperty] = bp;
                if (radius is { } br) wanted[Border.CornerRadiusProperty] = br;
                ApplyBorder(wanted, Border.BorderBrushProperty, Border.BorderThicknessProperty, style, borderBrush, sides, borderWidth);
                break;
            case Control c:
                if (background != null) wanted[Control.BackgroundProperty] = (object?)paint ?? Brushes.Transparent;
                if (padding is { } cp) wanted[Control.PaddingProperty] = cp;
                if (radius is { } cr) wanted[CornerRadiusProperty] = cr;
                if (textFill != null) wanted[Control.ForegroundProperty] = textFill;
                ApplyBorder(wanted, Control.BorderBrushProperty, Control.BorderThicknessProperty, style, borderBrush, sides, borderWidth);
                break;
            case TextBlock t:
                if (background != null) wanted[TextBlock.BackgroundProperty] = (object?)paint ?? Brushes.Transparent;
                if (padding is { } tp) wanted[TextBlock.PaddingProperty] = tp;
                if (style["-fx-strikethrough"] == "true" || style["-fx-underline"] == "true")
                {
                    var deco = new TextDecorationCollection();
                    if (style["-fx-strikethrough"] == "true") deco.Add(TextDecorations.Strikethrough);
                    if (style["-fx-underline"] == "true") deco.Add(TextDecorations.Underline);
                    wanted[TextBlock.TextDecorationsProperty] = deco;
                }
                break;
            case Panel panel:
                if (background != null) wanted[Panel.BackgroundProperty] = (object?)paint ?? Brushes.Transparent;
                break;
            case Shape shape:
                if (CssValues.Paint(style["-fx-fill"]) is { } fill) wanted[Shape.FillProperty] = fill;
                if (style["-fx-stroke"] is { } stroke) wanted[Shape.StrokeProperty] = (object?)CssValues.Paint(stroke) ?? Brushes.Transparent;
                if (CssValues.Size(style["-fx-stroke-width"]) is { } sw) wanted[Shape.StrokeThicknessProperty] = sw;
                if (style["-fx-stroke-dash-array"] is { } dash)
                    wanted[Shape.StrokeDashArrayProperty] = new DoubleCollection(dash.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => (CssValues.Size(x) ?? 1) / Math.Max(1, CssValues.Size(style["-fx-stroke-width"]) ?? 1)));
                break;
        }

        // JavaFX 단추 · 입력칸 · 콤보 · 목록의 기본 테두리는 겹쳐 칠한 바탕이라, 바탕색을 정하면 같이 사라진다 (테두리를 따로 안 줬으면)
        if (style.Has("-fx-background-color") && !style.Has("-fx-border-color") && !style.Has("-fx-border-width"))
        {
            if (e is FxButton || Has(e, "combo-box"))
                wanted[Border.BorderThicknessProperty] = new Thickness(0);
            else if (e is TextBox or ListBox)
                wanted[Control.BorderThicknessProperty] = new Thickness(0);
        }

        // 글자색 — 글자를 품은 것 밑으로 물려준다 (단추 · 이름표 안쪽 글자가 받게)
        if (e is not Control and not Shape)
        {
            var fill = textFill ?? (e is TextBlock ? CssValues.Paint(style["-fx-fill"]) : null);
            if (fill != null)
                wanted[TextElement.ForegroundProperty] = fill;
        }

        // 글꼴 — WPF 도 밑으로 물려주니 JavaFX 처럼 상자에 걸면 안쪽 글자가 따른다
        if (CssValues.Size(style["-fx-font-size"]) is { } size && size > 0) wanted[TextElement.FontSizeProperty] = size;
        if (CssValues.Weight(style["-fx-font-weight"]) is { } weight) wanted[TextElement.FontWeightProperty] = weight;
        if (style["-fx-font-style"] is { } fs) wanted[TextElement.FontStyleProperty] = fs.Contains("italic") ? FontStyles.Italic : FontStyles.Normal;
        if (style["-fx-font-family"] is { } family && e is not Window) wanted[TextElement.FontFamilyProperty] = FxFonts.Family(family);

        if (style["-fx-opacity"] is { } op && double.TryParse(op, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var opacity))
            wanted[UIElement.OpacityProperty] = opacity;
        if (style["-fx-cursor"] is { } cursor)
            wanted[FrameworkElement.CursorProperty] = cursor.Trim() switch
            {
                "hand" => Cursors.Hand,
                "text" => Cursors.IBeam,
                "move" => Cursors.SizeAll,
                "crosshair" => Cursors.Cross,
                "wait" => Cursors.Wait,
                "se-resize" or "nw-resize" => Cursors.SizeNWSE,
                "ne-resize" or "sw-resize" => Cursors.SizeNESW,
                "h-resize" or "e-resize" or "w-resize" => Cursors.SizeWE,
                "v-resize" or "n-resize" or "s-resize" => Cursors.SizeNS,
                _ => Cursors.Arrow,
            };
        if (style.Has("-fx-effect"))
            wanted[UIElement.EffectProperty] = (object?)CssValues.Shadow(style["-fx-effect"]) ?? DependencyProperty.UnsetValue;

        Size("-fx-pref-width", FrameworkElement.WidthProperty);
        Size("-fx-pref-height", FrameworkElement.HeightProperty);
        Size("-fx-min-width", FrameworkElement.MinWidthProperty);
        Size("-fx-min-height", FrameworkElement.MinHeightProperty);
        Size("-fx-max-width", FrameworkElement.MaxWidthProperty);
        Size("-fx-max-height", FrameworkElement.MaxHeightProperty);

        // 지난번에 입혔는데 이번엔 없는 건 코드가 넣었던 값으로
        foreach (var dp in s.Applied.ToList())
        {
            if (wanted.ContainsKey(dp))
                continue;
            Restore(e, s, dp);
            s.Applied.Remove(dp);
        }
        foreach (var (dp, value) in wanted)
        {
            if (!s.Base.ContainsKey(dp))
                s.Base[dp] = e.ReadLocalValue(dp);
            if (value == DependencyProperty.UnsetValue)
                Restore(e, s, dp);
            else if (!Equals(e.GetValue(dp), value))
                e.SetValue(dp, value);
            s.Applied.Add(dp);
        }

        ApplyShape(e, style["-fx-shape"]);
        DashAdorner.Apply(e, style);
        (e as ICssTarget)?.ApplyCss(style);

        void Size(string name, DependencyProperty dp)
        {
            if (CssValues.Size(style[name]) is { } v && v >= 0)
                wanted[dp] = v;
        }
    }

    private static readonly DependencyProperty ShapeProperty = DependencyProperty.RegisterAttached(
        "Shape", typeof(Geometry), typeof(Css), new PropertyMetadata(null));

    /// <summary>-fx-shape — 요소를 그 모양으로 깎는다 (크기에 맞춰 늘린다, -fx-scale-shape 기본값처럼)</summary>
    private static void ApplyShape(FrameworkElement e, string? path)
    {
        var had = e.GetValue(ShapeProperty) as Geometry;
        if (path == null)
        {
            if (had != null)
            {
                e.ClearValue(ShapeProperty);
                e.ClearValue(UIElement.ClipProperty);
            }
            return;
        }
        Geometry geometry;
        try
        {
            geometry = Geometry.Parse(path.Trim().Trim('"'));
        }
        catch (FormatException)
        {
            return;
        }
        var first = had == null;
        e.SetValue(ShapeProperty, geometry);
        Fit(e);
        if (first)
            e.SizeChanged += (_, _) => Fit(e);

        static void Fit(FrameworkElement e)
        {
            if (e.GetValue(ShapeProperty) is not Geometry g || e.ActualWidth <= 0)
                return;
            var b = g.Bounds;
            var clip = g.Clone();
            clip.Transform = new MatrixTransform(e.ActualWidth / Math.Max(1e-6, b.Right), 0, 0, e.ActualHeight / Math.Max(1e-6, b.Bottom), 0, 0);
            e.Clip = clip;
        }
    }

    private static void Restore(FrameworkElement e, State s, DependencyProperty dp)
    {
        if (s.Base.TryGetValue(dp, out var original) && original != DependencyProperty.UnsetValue && original is not Expression)
            e.SetValue(dp, original);
        else
            e.ClearValue(dp);
    }

    private static void ApplyBorder(Dictionary<DependencyProperty, object> wanted, DependencyProperty brushProp, DependencyProperty widthProp,
        CssStyle style, Brush? brush, bool[] sides, Thickness? width)
    {
        if (!style.Has("-fx-border-color") && width == null)
            return;
        if (style.Has("-fx-border-color"))
            wanted[brushProp] = (object?)brush ?? Brushes.Transparent;
        var w = width ?? new Thickness(style.Has("-fx-border-color") && brush != null ? 1 : 0);
        // 투명한 변은 두께를 0 으로 (WPF 테두리는 색이 하나뿐이라)
        w = new Thickness(sides[3] ? w.Left : 0, sides[0] ? w.Top : 0, sides[1] ? w.Right : 0, sides[2] ? w.Bottom : 0);
        wanted[widthProp] = w;
    }
}
