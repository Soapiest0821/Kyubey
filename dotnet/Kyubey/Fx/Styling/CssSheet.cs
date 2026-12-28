using System.Text;
using System.Text.RegularExpressions;

namespace Kyubey.Fx.Styling;

/// <summary>
/// JavaFX CSS 한 장 — Java 판 style.css 를 그대로 읽는다.
///
/// 셀렉터는 Java 판이 쓰는 만큼만 알아듣는다: 클래스 묶음(.a.b), 자손(공백), 자식(&gt;),
/// :hover :focused :selected 같은 상태, 그리고 * (모두). 타입 셀렉터(Label 같은 것)는 안 쓰니 무시한다.
/// </summary>
public sealed partial class CssSheet
{
    public sealed record Compound(string[] Classes, string[] Pseudos, bool Universal);

    /// <summary>오른쪽부터 왼쪽으로: Parts[0] 이 맨 끝(스타일을 받는 것), Combinators[i] 는 Parts[i] 와 Parts[i+1] 사이 (' ' 또는 '&gt;')</summary>
    public sealed record Selector(Compound[] Parts, char[] Combinators, int Specificity);

    public sealed record Rule(Selector Selector, IReadOnlyList<KeyValuePair<string, string>> Declarations, int Order);

    private readonly List<Rule> rules = new();
    /// <summary>맨 끝 클래스로 찾아 두는 색인 (클래스 없는 셀렉터는 Universal 에)</summary>
    private readonly Dictionary<string, List<Rule>> byClass = new();
    private readonly List<Rule> universal = new();

    /// <summary>앞쪽(조상) 자리에 상태가 붙은 클래스들 — 그 상태가 바뀌면 자손까지 다시 칠해야 한다</summary>
    public HashSet<string> AncestorStateClasses { get; } = new();

    public IReadOnlyList<Rule> Rules => rules;

    public static CssSheet Parse(string css)
    {
        var sheet = new CssSheet();
        sheet.Load(css);
        return sheet;
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();

    private void Load(string css)
    {
        css = Comments().Replace(css, " ");
        var order = 0;
        var i = 0;
        while (i < css.Length)
        {
            var open = css.IndexOf('{', i);
            if (open < 0)
                break;
            var close = FindClose(css, open);
            var selectorText = css[i..open].Trim();
            var body = css[(open + 1)..close];
            i = close + 1;

            // @font-face 같은 건 안 쓴다
            if (selectorText.StartsWith('@'))
                continue;

            var declarations = ParseDeclarations(body);
            if (declarations.Count == 0)
                continue;
            foreach (var one in SplitTop(selectorText, ','))
            {
                var selector = ParseSelector(one.Trim());
                if (selector == null)
                    continue;
                var rule = new Rule(selector, declarations, order++);
                rules.Add(rule);
                Index(rule);
            }
        }
    }

    private static int FindClose(string css, int open)
    {
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            if (css[i] == '{')
                depth++;
            else if (css[i] == '}' && --depth == 0)
                return i;
        }
        return css.Length - 1;
    }

    private void Index(Rule rule)
    {
        var last = rule.Selector.Parts[0];
        if (last.Classes.Length == 0)
            universal.Add(rule);
        else
        {
            if (!byClass.TryGetValue(last.Classes[0], out var list))
                byClass[last.Classes[0]] = list = new List<Rule>();
            list.Add(rule);
        }
        for (var p = 1; p < rule.Selector.Parts.Length; p++)
        {
            if (rule.Selector.Parts[p].Pseudos.Length > 0)
            {
                foreach (var c in rule.Selector.Parts[p].Classes)
                    AncestorStateClasses.Add(c);
            }
        }
    }

    /// <summary>이 클래스들을 가진 것에 걸릴 수 있는 규칙들 (아직 조건은 안 맞춰 본 것)</summary>
    public IEnumerable<Rule> Candidates(IReadOnlyCollection<string> classes)
    {
        foreach (var rule in universal)
            yield return rule;
        foreach (var c in classes)
        {
            if (byClass.TryGetValue(c, out var list))
            {
                foreach (var rule in list)
                    yield return rule;
            }
        }
    }

    /// <summary>"a: b; c: d" — 괄호 · 따옴표 안의 ; 는 안 끊는다</summary>
    public static List<KeyValuePair<string, string>> ParseDeclarations(string body)
    {
        var list = new List<KeyValuePair<string, string>>();
        foreach (var part in SplitTop(body, ';'))
        {
            var colon = part.IndexOf(':');
            if (colon <= 0)
                continue;
            var name = part[..colon].Trim().ToLowerInvariant();
            var value = part[(colon + 1)..].Trim();
            if (name.Length > 0 && value.Length > 0)
                list.Add(new(name, value));
        }
        return list;
    }

    /// <summary>괄호 · 따옴표 바깥의 sep 로만 자른다</summary>
    public static List<string> SplitTop(string text, char sep)
    {
        var parts = new List<string>();
        var depth = 0;
        char quote = '\0';
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == quote)
                    quote = '\0';
                continue;
            }
            if (c is '"' or '\'')
                quote = c;
            else if (c == '(')
                depth++;
            else if (c == ')')
                depth--;
            else if (c == sep && depth == 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts.Where(p => p.Trim().Length > 0).ToList();
    }

    private static Selector? ParseSelector(string text)
    {
        if (text.Length == 0)
            return null;
        var compounds = new List<Compound>();
        var combinators = new List<char>();
        var tokens = new List<string>();
        var sb = new StringBuilder();
        foreach (var c in text)
        {
            if (c == '>')
            {
                Flush();
                tokens.Add(">");
            }
            else if (char.IsWhiteSpace(c))
                Flush();
            else
                sb.Append(c);
        }
        Flush();

        var pending = ' ';
        var first = true;
        foreach (var token in tokens)
        {
            if (token == ">")
            {
                pending = '>';
                continue;
            }
            var compound = ParseCompound(token);
            if (compound == null)
                return null;
            if (!first)
                combinators.Add(pending);
            compounds.Add(compound);
            pending = ' ';
            first = false;
        }
        if (compounds.Count == 0)
            return null;

        compounds.Reverse();
        combinators.Reverse();
        var specificity = compounds.Sum(c => c.Classes.Length * 10 + c.Pseudos.Length * 10);
        return new Selector(compounds.ToArray(), combinators.ToArray(), specificity);

        void Flush()
        {
            if (sb.Length > 0)
            {
                tokens.Add(sb.ToString());
                sb.Clear();
            }
        }
    }

    private static Compound? ParseCompound(string token)
    {
        var classes = new List<string>();
        var pseudos = new List<string>();
        var universalHit = false;
        var i = 0;
        while (i < token.Length)
        {
            var c = token[i];
            if (c == '*')
            {
                universalHit = true;
                i++;
                continue;
            }
            if (c is '.' or ':')
            {
                var j = i + 1;
                while (j < token.Length && token[j] is not ('.' or ':'))
                    j++;
                var name = token[(i + 1)..j];
                (c == '.' ? classes : pseudos).Add(name);
                i = j;
                continue;
            }
            // 타입 셀렉터 (Label, Text …) — Java 판이 쓰는 몇 개는 클래스로 친다
            var k = i;
            while (k < token.Length && token[k] is not ('.' or ':'))
                k++;
            var type = token[i..k];
            classes.Add(type.ToLowerInvariant());
            i = k;
        }
        return new Compound(classes.ToArray(), pseudos.ToArray(), universalHit);
    }
}
