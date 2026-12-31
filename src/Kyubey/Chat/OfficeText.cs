using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Kyubey.Chat;

/// <summary>
/// docx · xlsx · pptx 에 든 글을 뽑는다. 셋 다 XML 을 묶은 zip 이라 오피스 없이 읽는다.
/// 이름공간이 판마다 달라서(Transitional · Strict) 태그는 이름만 보고 고른다. 그림 · 차트 · 머리글은 안 읽는다.
/// </summary>
public static partial class OfficeText
{
    public static readonly string[] Exts = { "docx", "xlsx", "pptx" };

    /// <summary>zip 안의 조각 하나를 풀었을 때의 한도 — 부풀린 파일이 메모리를 다 먹지 않게</summary>
    private const int MaxPart = 64 * 1024 * 1024;

    /// <summary>maxChars 를 넘기면 거기서 그만 읽는다. 깨진 파일이면 InvalidDataException · XmlException</summary>
    public static string Read(string ext, byte[] bytes, int maxChars)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        return ext switch
        {
            "docx" => Word(zip, maxChars),
            "xlsx" => Excel(zip, maxChars),
            "pptx" => Slides(zip, maxChars),
            _ => throw new InvalidDataException(ext),
        };
    }

    private static XElement? Part(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name.TrimStart('/'));
        if (entry == null)
            return null;
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int got;
        while ((got = stream.Read(buffer)) > 0)
        {
            copy.Write(buffer, 0, got);
            if (copy.Length > MaxPart)
                throw new InvalidDataException("너무 큰 조각: " + name);
        }
        copy.Position = 0;
        // DTD 는 기본으로 막혀 있다 (XmlReaderSettings.DtdProcessing = Prohibit)
        using var reader = XmlReader.Create(copy, new XmlReaderSettings { XmlResolver = null });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root;
    }

    private static XElement Must(ZipArchive zip, string name) => Part(zip, name) ?? throw new InvalidDataException("없음: " + name);

    private static IEnumerable<XElement> All(XElement? e, string name) => e?.Descendants().Where(d => d.Name.LocalName == name) ?? [];

    private static XElement? Child(XElement? e, string name) => e?.Elements().FirstOrDefault(d => d.Name.LocalName == name);

    private static string? Attr(XElement? e, string name) => e?.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;

    private static string? RelId(XElement e) =>
        e.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0)?.Value;

    /// <summary>part 가 가리키는 조각들 — id → (종류, zip 안의 자리)</summary>
    private static Dictionary<string, (string Type, string Path)> Rels(ZipArchive zip, string part)
    {
        var slash = part.LastIndexOf('/');
        var dir = part[..(slash + 1)];
        var found = new Dictionary<string, (string, string)>();
        foreach (var rel in All(Part(zip, dir + "_rels/" + part[(slash + 1)..] + ".rels"), "Relationship"))
        {
            if (Attr(rel, "Id") is not { } id || Attr(rel, "Target") is not { } target || Attr(rel, "TargetMode") == "External")
                continue;
            var steps = new List<string>();
            foreach (var step in ((target.StartsWith('/') ? "" : dir) + target).Split('/'))
            {
                if (step == ".." && steps.Count > 0)
                    steps.RemoveAt(steps.Count - 1);
                else if (step.Length > 0 && step != "." && step != "..")
                    steps.Add(step);
            }
            var type = Attr(rel, "Type") ?? "";
            found[id] = (type[(type.LastIndexOf('/') + 1)..], string.Join('/', steps));
        }
        return found;
    }

    // ── docx ──

    private static string Word(ZipArchive zip, int max)
    {
        var sb = new StringBuilder();
        WordBlocks(Child(Must(zip, "word/document.xml"), "body"), sb, max);
        return sb.ToString();
    }

    private static void WordBlocks(XElement? parent, StringBuilder sb, int max)
    {
        foreach (var e in parent?.Elements() ?? [])
        {
            if (sb.Length > max)
                return;
            switch (e.Name.LocalName)
            {
                case "p":
                    var text = WordLine(e);
                    if (text.Length == 0)
                        break;
                    var props = Child(e, "pPr");
                    var style = Attr(Child(props, "pStyle"), "val") ?? "";
                    var heading = HeadingStyle().Match(style);
                    if (heading.Success)
                        sb.Append('#', int.Parse(heading.Groups[1].Value)).Append(' ');
                    else if (Child(props, "numPr") != null)
                        sb.Append("- ");
                    sb.Append(text).Append('\n');
                    break;
                case "tbl":
                    foreach (var row in e.Elements().Where(r => r.Name.LocalName == "tr"))
                        sb.Append(string.Join(" | ", row.Elements().Where(c => c.Name.LocalName == "tc")
                            .Select(c => string.Join(" ", All(c, "p").Select(WordLine)).Trim()))).Append('\n');
                    sb.Append('\n');
                    break;
                case "sdt" or "sdtContent" or "ins" or "customXml":
                    WordBlocks(e, sb, max);
                    break;
            }
        }
    }

    [GeneratedRegex(@"^(?:Heading|제목)?\s*([1-6])$", RegexOptions.IgnoreCase)]
    private static partial Regex HeadingStyle();

    private static string WordLine(XElement p)
    {
        var sb = new StringBuilder();
        foreach (var e in p.Descendants())
        {
            // 글상자는 같은 내용이 Choice · Fallback 두 벌로 들어 있다
            if (e.Name.LocalName is not ("t" or "tab" or "br") || e.Ancestors().TakeWhile(a => a != p).Any(a => a.Name.LocalName is "Fallback" or "pPr"))
                continue;
            sb.Append(e.Name.LocalName switch { "t" => e.Value, "tab" => "\t", _ => " " });
        }
        return sb.ToString().Trim();
    }

    // ── xlsx ──

    /// <summary>시트마다 "행 번호: 칸 | 칸". 수식은 계산해 둔 값이 있으면 "값 (=수식)", 없으면 수식만</summary>
    private static string Excel(ZipArchive zip, int max)
    {
        const string book = "xl/workbook.xml";
        var workbook = Must(zip, book);
        var rels = Rels(zip, book);
        var shared = All(Rels(zip, book).Values.FirstOrDefault(r => r.Type == "sharedStrings").Path is { } strings ? Part(zip, strings) : null, "si")
            .Select(Rich).ToList();
        var dates = DateStyles(rels.Values.FirstOrDefault(r => r.Type == "styles").Path is { } styles ? Part(zip, styles) : null);
        var from1904 = Attr(All(workbook, "workbookPr").FirstOrDefault(), "date1904") is "1" or "true";

        var sb = new StringBuilder();
        foreach (var sheet in All(workbook, "sheet"))
        {
            if (sb.Length > max)
                break;
            if (RelId(sheet) is not { } id || !rels.TryGetValue(id, out var rel) || rel.Type != "worksheet")
                continue;
            sb.Append("[시트: ").Append(Attr(sheet, "name")).Append(Attr(sheet, "state") is null or "visible" ? "" : " (숨김)").Append("]\n");
            var at = 0;
            foreach (var row in All(Part(zip, rel.Path), "row"))
            {
                if (sb.Length > max)
                    break;
                at = int.TryParse(Attr(row, "r"), out var n) ? n : at + 1;
                var cells = new List<string>();
                foreach (var cell in row.Elements().Where(c => c.Name.LocalName == "c"))
                {
                    var value = Cell(cell, shared, dates, from1904);
                    var column = Attr(cell, "r") is { } r ? Column(r) : cells.Count;
                    if (value.Length == 0 || column < cells.Count)
                        continue;
                    while (cells.Count < column)
                        cells.Add("");
                    cells.Add(value);
                }
                if (cells.Count > 0)
                    sb.Append(at).Append(": ").Append(string.Join(" | ", cells)).Append('\n');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>"C12" → 2. 엑셀의 마지막 칸(XFD)을 넘으면 거기까지로</summary>
    private static int Column(string reference)
    {
        var n = 0;
        foreach (var c in reference.TakeWhile(char.IsAsciiLetterUpper).Take(3))
            n = n * 26 + (c - 'A' + 1);
        return Math.Clamp(n - 1, 0, 16383);
    }

    /// <summary>글자 조각을 잇는다. 읽는 법(rPh)은 뺀다</summary>
    private static string Rich(XElement e) =>
        string.Concat(All(e, "t").Where(t => t.Parent?.Name.LocalName != "rPh").Select(t => t.Value));

    private static string Cell(XElement cell, List<string> shared, HashSet<int> dates, bool from1904)
    {
        var raw = Child(cell, "v")?.Value ?? "";
        var type = Attr(cell, "t") ?? "n";
        var value = type switch
        {
            "s" => int.TryParse(raw, out var i) && i >= 0 && i < shared.Count ? shared[i] : "",
            "inlineStr" => Child(cell, "is") is { } inline ? Rich(inline) : "",
            "b" => raw == "1" ? "TRUE" : "FALSE",
            "n" when double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) =>
                int.TryParse(Attr(cell, "s"), out var style) && dates.Contains(style) ? Date(number, from1904)
                    : number.ToString("0.##########", CultureInfo.InvariantCulture),
            _ => raw,
        };
        value = value.Replace("\r", "").Replace('\n', ' ').Trim();
        var formula = Child(cell, "f")?.Value;
        if (string.IsNullOrWhiteSpace(formula))
            return value;
        return raw.Length == 0 ? "=" + formula : value + " (=" + formula + ")";
    }

    private static string Date(double serial, bool from1904)
    {
        if (from1904)
            serial += 1462;
        if (serial is < 0 or > 2958465)
            return serial.ToString(CultureInfo.InvariantCulture);
        var at = DateTime.FromOADate(serial);
        return serial < 1 ? at.ToString("HH:mm") : at.TimeOfDay == TimeSpan.Zero ? at.ToString("yyyy-MM-dd") : at.ToString("yyyy-MM-dd HH:mm");
    }

    [GeneratedRegex("\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.")]
    private static partial Regex FormatNoise();

    /// <summary>날짜 · 시각으로 보이는 칸 모양 번호들</summary>
    private static HashSet<int> DateStyles(XElement? styles)
    {
        var custom = new HashSet<int>();
        foreach (var format in All(styles, "numFmt"))
            if (int.TryParse(Attr(format, "numFmtId"), out var id) && FormatNoise().Replace(Attr(format, "formatCode") ?? "", "").AsSpan().IndexOfAny("ymdhsYMDHS") >= 0)
                custom.Add(id);
        var found = new HashSet<int>();
        var index = 0;
        foreach (var xf in Child(styles, "cellXfs")?.Elements() ?? [])
        {
            if (int.TryParse(Attr(xf, "numFmtId"), out var id) && (id is >= 14 and <= 22 or >= 27 and <= 36 or >= 45 and <= 47 or >= 50 and <= 58 || custom.Contains(id)))
                found.Add(index);
            index++;
        }
        return found;
    }

    // ── pptx ──

    private static string Slides(ZipArchive zip, int max)
    {
        const string show = "ppt/presentation.xml";
        var rels = Rels(zip, show);
        var sb = new StringBuilder();
        var number = 0;
        foreach (var slide in All(Must(zip, show), "sldId"))
        {
            if (sb.Length > max)
                break;
            number++;
            if (RelId(slide) is not { } id || !rels.TryGetValue(id, out var rel))
                continue;
            sb.Append("[슬라이드 ").Append(number).Append("]\n");
            Paragraphs(Part(zip, rel.Path), sb);
            if (Rels(zip, rel.Path).Values.FirstOrDefault(r => r.Type == "notesSlide").Path is { } notes)
            {
                var said = new StringBuilder();
                Paragraphs(Part(zip, notes), said);
                if (said.Length > 0)
                    sb.Append("(발표자 메모) ").Append(said);
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static void Paragraphs(XElement? slide, StringBuilder sb)
    {
        foreach (var p in All(slide, "p"))
        {
            if (p.Ancestors().Any(a => a.Name.LocalName == "Fallback"))
                continue;
            // 쪽 번호 · 날짜 칸(fld)은 뺀다
            var text = string.Concat(p.Elements().Where(r => r.Name.LocalName is "r" or "br")
                .Select(r => r.Name.LocalName == "br" ? " " : string.Concat(All(r, "t").Select(t => t.Value)))).Trim();
            if (text.Length > 0)
                sb.Append(text).Append('\n');
        }
    }
}
