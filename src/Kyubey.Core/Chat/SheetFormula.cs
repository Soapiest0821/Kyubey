using System.Text.RegularExpressions;

namespace Kyubey.Chat;

/// <summary>
/// 상대가 표에 적은 수식을 엑셀에 넣어도 되는지 본다. 문법이 틀린 수식이 하나라도 있으면 엑셀이 파일이 깨졌다며 안 열고,
/// WEBSERVICE · HYPERLINK · 바깥 파일 참조처럼 밖으로 나가는 수식은 받은 문서에 속아 적었을 수 있다 —
/// 그래서 아는 함수와 이 파일 안의 칸만 받는다.
/// </summary>
public sealed partial class SheetFormula
{
    /// <summary>함수마다 받을 수 있는 인수 개수 (적어도, 많아도)</summary>
    private static readonly Dictionary<string, (int Min, int Max)> functions = new()
    {
        ["SUM"] = (1, 50), ["AVERAGE"] = (1, 50), ["MIN"] = (1, 50), ["MAX"] = (1, 50), ["COUNT"] = (1, 50), ["COUNTA"] = (1, 50),
        ["PRODUCT"] = (1, 50), ["MEDIAN"] = (1, 50), ["SUMPRODUCT"] = (1, 50), ["SUBTOTAL"] = (2, 50), ["CONCATENATE"] = (1, 50),
        ["COUNTIF"] = (2, 2), ["COUNTIFS"] = (2, 20), ["SUMIF"] = (2, 3), ["SUMIFS"] = (3, 21), ["AVERAGEIF"] = (2, 3), ["COUNTBLANK"] = (1, 1),
        ["IF"] = (2, 3), ["IFERROR"] = (2, 2), ["AND"] = (1, 50), ["OR"] = (1, 50), ["NOT"] = (1, 1),
        ["ROUND"] = (2, 2), ["ROUNDUP"] = (2, 2), ["ROUNDDOWN"] = (2, 2), ["INT"] = (1, 1), ["ABS"] = (1, 1), ["MOD"] = (2, 2),
        ["RANK"] = (2, 3), ["LARGE"] = (2, 2), ["SMALL"] = (2, 2), ["VLOOKUP"] = (3, 4), ["HLOOKUP"] = (3, 4), ["INDEX"] = (2, 3), ["MATCH"] = (2, 3),
        ["TODAY"] = (0, 0), ["DATE"] = (3, 3), ["YEAR"] = (1, 1), ["MONTH"] = (1, 1), ["DAY"] = (1, 1), ["WEEKDAY"] = (1, 2),
        ["DATEDIF"] = (3, 3), ["EDATE"] = (2, 2), ["EOMONTH"] = (2, 2), ["TEXT"] = (2, 2), ["LEFT"] = (1, 2), ["RIGHT"] = (1, 2),
        ["MID"] = (3, 3), ["LEN"] = (1, 1), ["PMT"] = (3, 5),
    };

    private const int MaxLength = 1000;
    private const int MaxDepth = 20;

    [GeneratedRegex(@"\G\s*(?:(?<str>""(?:[^""]|"""")*"")|(?<sheet>'(?:[^']|'')+'!|[\p{L}_][\p{L}\p{N}_]*!)|(?<cell>\$?[A-Za-z]{1,3}\$?[1-9]\d{0,6})(?![\p{L}\p{N}_(])|(?<num>\d+(?:\.\d+)?)|(?<word>[A-Za-z]+)|(?<op><=|>=|<>|[-+*/^&=<>%,:()]))")]
    private static partial Regex Token();

    private readonly List<(string Kind, string Text)> tokens = new();
    private readonly IReadOnlyCollection<string> sheets;
    private readonly string own;
    private readonly int row;
    private readonly int column;
    private int at;
    private int depth;

    private SheetFormula(string formula, IReadOnlyCollection<string> sheets, string own, int row, int column)
    {
        this.sheets = sheets;
        this.own = own;
        this.row = row;
        this.column = column;
        var end = formula.TrimEnd().Length;
        for (var i = 0; i < end;)
        {
            var m = Token().Match(formula, i);
            if (!m.Success)
                throw new FormatException("모르는 글자: " + formula[i]);
            var kind = new[] { "str", "sheet", "cell", "num", "word", "op" }.First(k => m.Groups[k].Success);
            tokens.Add((kind, m.Groups[kind].Value));
            i = m.Index + m.Length;
        }
    }

    /// <summary>formula(= 는 뺀 것)를 own 시트의 row · column(1부터) 칸에 넣어도 되면 null, 안 되면 까닭</summary>
    public static string? Problem(string formula, IReadOnlyCollection<string> sheets, string own, int row, int column)
    {
        if (formula.Length > MaxLength)
            return "너무 긺";
        try
        {
            var parser = new SheetFormula(formula, sheets, own, row, column);
            parser.Expression();
            return parser.at < parser.tokens.Count ? "끝이 이상함: " + parser.tokens[parser.at].Text : null;
        }
        catch (FormatException e)
        {
            return e.Message;
        }
    }

    private string Peek => at < tokens.Count && tokens[at].Kind == "op" ? tokens[at].Text : "";

    private bool Eat(string op)
    {
        if (Peek != op)
            return false;
        at++;
        return true;
    }

    private void Expression()
    {
        if (++depth > MaxDepth)
            throw new FormatException("너무 깊음");
        Operand();
        while (Peek is "+" or "-" or "*" or "/" or "^" or "&" or "=" or "<" or ">" or "<=" or ">=" or "<>")
        {
            at++;
            Operand();
        }
        depth--;
    }

    private void Operand()
    {
        while (Peek is "+" or "-")
            at++;
        if (Eat("("))
        {
            Expression();
            Close();
        }
        else
        {
            if (at >= tokens.Count)
                throw new FormatException("중간에 끊김");
            var (kind, text) = tokens[at++];
            switch (kind)
            {
                case "str" or "num":
                    break;
                case "sheet":
                    var name = text[..^1].Trim('\'').Replace("''", "'");
                    if (!sheets.Contains(name, StringComparer.OrdinalIgnoreCase))
                        throw new FormatException("없는 시트: " + name);
                    if (at >= tokens.Count || tokens[at].Kind != "cell")
                        throw new FormatException("시트 이름 뒤에 칸이 없음");
                    Range(tokens[at++].Text, string.Equals(name, own, StringComparison.OrdinalIgnoreCase));
                    break;
                case "cell":
                    Range(text, true);
                    break;
                case "word" when text.ToUpperInvariant() is "TRUE" or "FALSE" && Peek != "(":
                    break;
                case "word":
                    Call(text.ToUpperInvariant());
                    break;
                default:
                    throw new FormatException("여기 올 수 없음: " + text);
            }
        }
        while (Eat("%")) { }
    }

    private void Close()
    {
        if (!Eat(")"))
            throw new FormatException("괄호가 안 닫힘");
    }

    private void Call(string name)
    {
        if (!functions.TryGetValue(name, out var count))
            throw new FormatException("못 쓰는 함수: " + name);
        if (!Eat("("))
            throw new FormatException("함수에 괄호가 없음: " + name);
        var given = 0;
        if (Peek != ")")
        {
            do
            {
                Expression();
                given++;
            }
            while (Eat(","));
        }
        Close();
        if (given < count.Min || given > count.Max)
            throw new FormatException(name + " 인수 개수가 틀림");
    }

    /// <summary>칸 하나나 범위. 제 칸이 들어 있으면 돌고 도는 수식이라 안 된다</summary>
    private void Range(string from, bool here)
    {
        var to = from;
        if (Eat(":"))
        {
            if (at >= tokens.Count || tokens[at].Kind != "cell")
                throw new FormatException("범위 끝이 없음");
            to = tokens[at++].Text;
        }
        var (r1, c1) = Place(from);
        var (r2, c2) = Place(to);
        if (here && row >= Math.Min(r1, r2) && row <= Math.Max(r1, r2) && column >= Math.Min(c1, c2) && column <= Math.Max(c1, c2))
            throw new FormatException("제 칸을 스스로 가리킴: " + (from == to ? from : from + ":" + to));
    }

    private static (int Row, int Column) Place(string cell)
    {
        var plain = cell.Replace("$", "").ToUpperInvariant();
        var letters = plain.TakeWhile(char.IsAsciiLetterUpper).Count();
        var column = plain[..letters].Aggregate(0, (n, c) => n * 26 + (c - 'A' + 1));
        var row = int.Parse(plain[letters..]);
        if (column > 16384 || row > 1048576)
            throw new FormatException("없는 칸: " + cell);
        return (row, column);
    }
}
