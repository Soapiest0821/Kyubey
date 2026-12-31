using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Kyubey.Chat;

/// <summary>
/// 상대가 JSON 으로 적은 서류 내용(ChatPaper)을 xlsx · docx 파일로 굽는다. 오피스가 없어도 된다.
/// 못 쓰는 수식은 글자로 남기고 problems 에 적는다. JSON 모양이 아예 틀렸으면 FormatException.
/// </summary>
public static partial class OfficeFile
{
    private const string Head = "http://schemas.openxmlformats.org/";
    private static readonly XNamespace R = Head + "officeDocument/2006/relationships";
    private static readonly XNamespace S = Head + "spreadsheetml/2006/main";
    private static readonly XNamespace W = Head + "wordprocessingml/2006/main";
    private const string Font = "맑은 고딕";

    private const int MaxRows = 2000;
    private const int MaxColumns = 50;
    private const int MaxSheets = 10;
    private const int MaxCell = 5000;

    private static byte[] Zip(string main, string mainType, string rootDir, List<(string Name, string RelType, string ContentType, XElement Xml)> parts, XElement body)
    {
        XNamespace types = Head + "package/2006/content-types", rels = Head + "package/2006/relationships";
        XElement Rel(string id, string type, string target) =>
            new(rels + "Relationship", new XAttribute("Id", id), new XAttribute("Type", R.NamespaceName + "/" + type), new XAttribute("Target", target));
        XElement Override(string path, string type) =>
            new(types + "Override", new XAttribute("PartName", "/" + path), new XAttribute("ContentType", type));

        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            void Put(string path, XElement xml)
            {
                using var stream = zip.CreateEntry(path).Open();
                using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
                new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), xml).Save(writer);
            }
            Put("[Content_Types].xml", new XElement(types + "Types",
                new XElement(types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                Override(rootDir + main, mainType), parts.Select(p => Override(rootDir + p.Name, p.ContentType))));
            Put("_rels/.rels", new XElement(rels + "Relationships", Rel("rId1", "officeDocument", rootDir + main)));
            Put(rootDir + main, body);
            Put(rootDir + "_rels/" + main + ".rels", new XElement(rels + "Relationships", parts.Select((p, i) => Rel("rId" + (i + 1), p.RelType, p.Name))));
            foreach (var part in parts)
                Put(rootDir + part.Name, part.Xml);
        }
        return memory.ToArray();
    }

    /// <summary>XML 에 못 넣는 글자를 뺀 글</summary>
    private static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i]))
                sb.Append(text[i]);
            else if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i]))
                sb.Append(text[i]).Append(text[++i]);
        }
        return sb.Length <= MaxCell ? sb.ToString() : sb.ToString(0, char.IsHighSurrogate(sb[MaxCell - 1]) ? MaxCell - 1 : MaxCell);
    }

    private static string Str(JsonNode? node) => node switch
    {
        null => "",
        JsonValue v when v.TryGetValue(out string? s) => s,
        JsonValue v => v.ToJsonString(),
        _ => throw new FormatException("글이 올 자리에 다른 게 있음"),
    };

    private static JsonArray List(JsonNode? node, string what) => node as JsonArray ?? throw new FormatException(what + " 목록이 없음");

    /// <summary>한글은 두 칸으로 센 너비</summary>
    private static int Wide(string text) => text.Split('\n').Max(l => l.Sum(c => c >= 0x1100 ? 2 : 1));

    // ── xlsx ──

    /// <summary>열 모양 이름 → 칸 모양 번호 (Styles 의 cellXfs 차례). 0 은 글, 1 은 머리 줄</summary>
    private static readonly Dictionary<string, int> formats = new() { ["text"] = 0, ["number"] = 2, ["decimal"] = 3, ["won"] = 4, ["percent"] = 5, ["date"] = 6 };

    [GeneratedRegex(@"[\[\]:*?/\\\p{Cc}]")]
    private static partial Regex NotInSheetName();

    public static byte[] Excel(JsonNode root, List<string> problems)
    {
        var sheets = List(root["sheets"], "sheets").OfType<JsonObject>().Take(MaxSheets).ToList();
        if (sheets.Count == 0)
            throw new FormatException("시트가 하나도 없음");
        var names = new List<string>();
        foreach (var sheet in sheets)
        {
            var name = NotInSheetName().Replace(Clean(Str(sheet["name"])), " ").Trim(' ', '\'');
            if (name.Length > 28)
                name = name[..28].Trim();
            if (name.Length == 0)
                name = "시트" + (names.Count + 1);
            var unique = name;
            for (var n = 2; names.Contains(unique, StringComparer.OrdinalIgnoreCase); n++)
                unique = name + " " + n;
            names.Add(unique);
        }
        var parts = sheets.Select((sheet, i) => ("worksheets/sheet" + (i + 1) + ".xml", "worksheet",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml", Sheet(sheet, names, names[i], problems))).ToList();
        parts.Add(("styles.xml", "styles", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml", SheetStyles()));
        var book = new XElement(S + "workbook", new XAttribute(XNamespace.Xmlns + "r", R),
            new XElement(S + "sheets", names.Select((name, i) => new XElement(S + "sheet",
                new XAttribute("name", name), new XAttribute("sheetId", i + 1), new XAttribute(R + "id", "rId" + (i + 1))))),
            // 값 없이 수식만 넣으니 열 때 다 계산하게
            new XElement(S + "calcPr", new XAttribute("calcId", 191029), new XAttribute("fullCalcOnLoad", 1)));
        return Zip("workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml", "xl/", parts, book);
    }

    private static XElement Sheet(JsonObject sheet, List<string> names, string name, List<string> problems)
    {
        var rows = List(sheet["rows"], "rows").Take(MaxRows).ToList();
        if (rows.Count == 0)
            throw new FormatException("빈 시트: " + name);
        var styles = (sheet["formats"] as JsonArray)?.Select(f => formats.GetValueOrDefault(Str(f))).ToList() ?? [];
        var widths = new List<int>();
        var data = new XElement(S + "sheetData");
        for (var r = 1; r <= rows.Count; r++)
        {
            var line = new XElement(S + "row", new XAttribute("r", r));
            var cells = List(rows[r - 1], "칸").Take(MaxColumns).ToList();
            for (var c = 1; c <= cells.Count; c++)
            {
                if (widths.Count < c)
                    widths.Add(8);
                var style = r == 1 ? 1 : c <= styles.Count ? styles[c - 1] : 0;
                if (cells[c - 1] is not { } value)
                    continue;
                var text = Clean(Str(value));
                widths[c - 1] = Math.Max(widths[c - 1], text.StartsWith('=') ? 14 : Wide(text) + 4);
                var cell = new XElement(S + "c", new XAttribute("r", ColumnName(c) + r), new XAttribute("s", style));
                if (text.StartsWith('=') && text.Length > 1)
                {
                    var problem = SheetFormula.Problem(text[1..], names, name, r, c);
                    if (problem == null)
                    {
                        cell.Add(new XElement(S + "f", text[1..].Trim()));
                        line.Add(cell);
                        continue;
                    }
                    problems.Add(name + "!" + ColumnName(c) + r + " " + text + " → " + problem);
                }
                if (value is JsonValue v && !v.TryGetValue(out string? _) && !v.TryGetValue(out bool _)
                    && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
                    cell.Add(new XElement(S + "v", number.ToString("R", CultureInfo.InvariantCulture)));
                else if (style == formats["date"] && DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year >= 1901)
                    cell.Add(new XElement(S + "v", (int)day.ToOADate()));
                else
                    cell.Add(new XAttribute("t", "inlineStr"), new XElement(S + "is", new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text)));
                line.Add(cell);
            }
            data.Add(line);
        }
        if (widths.Count == 0)
            throw new FormatException("빈 시트: " + name);
        return new XElement(S + "worksheet",
            new XElement(S + "sheetViews", new XElement(S + "sheetView", new XAttribute("workbookViewId", 0),
                new XElement(S + "pane", new XAttribute("ySplit", 1), new XAttribute("topLeftCell", "A2"), new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen")))),
            new XElement(S + "cols", widths.Select((w, i) => new XElement(S + "col", new XAttribute("min", i + 1), new XAttribute("max", i + 1),
                new XAttribute("width", Math.Min(w, 50)), new XAttribute("customWidth", 1)))),
            data);
    }

    private static string ColumnName(int column)
    {
        var name = "";
        for (; column > 0; column = (column - 1) / 26)
            name = (char)('A' + (column - 1) % 26) + name;
        return name;
    }

    private static XElement SheetStyles()
    {
        XElement Side(string side) => new(S + side, new XAttribute("style", "thin"), new XElement(S + "color", new XAttribute("rgb", "FFBFC5DC")));
        XElement SheetFont(bool bold) => new(S + "font", bold ? new XElement(S + "b") : null, new XElement(S + "sz", new XAttribute("val", 11)),
            new XElement(S + "name", new XAttribute("val", Font)));
        XElement Fill(string pattern) => new(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", pattern),
            pattern == "solid" ? new XElement(S + "fgColor", new XAttribute("rgb", "FFDFE4F5")) : null));
        XElement Xf(int format, bool head = false) => new(S + "xf", new XAttribute("numFmtId", format), new XAttribute("fontId", head ? 1 : 0),
            new XAttribute("fillId", head ? 2 : 0), new XAttribute("borderId", 1), new XAttribute("xfId", 0), new XAttribute("applyNumberFormat", 1),
            new XAttribute("applyFont", 1), new XAttribute("applyFill", 1), new XAttribute("applyBorder", 1), new XAttribute("applyAlignment", 1),
            new XElement(S + "alignment", head ? new XAttribute("horizontal", "center") : null, new XAttribute("vertical", "center"), new XAttribute("wrapText", 1)));
        return new XElement(S + "styleSheet",
            new XElement(S + "numFmts", new XAttribute("count", 3),
                new XElement(S + "numFmt", new XAttribute("numFmtId", 164), new XAttribute("formatCode", "#,##0\"원\"")),
                new XElement(S + "numFmt", new XAttribute("numFmtId", 165), new XAttribute("formatCode", "0.0%")),
                new XElement(S + "numFmt", new XAttribute("numFmtId", 166), new XAttribute("formatCode", "yyyy-mm-dd"))),
            new XElement(S + "fonts", new XAttribute("count", 2), SheetFont(false), SheetFont(true)),
            new XElement(S + "fills", new XAttribute("count", 3), Fill("none"), Fill("gray125"), Fill("solid")),
            new XElement(S + "borders", new XAttribute("count", 2),
                new XElement(S + "border", new XElement(S + "left"), new XElement(S + "right"), new XElement(S + "top"), new XElement(S + "bottom"), new XElement(S + "diagonal")),
                new XElement(S + "border", Side("left"), Side("right"), Side("top"), Side("bottom"), new XElement(S + "diagonal"))),
            new XElement(S + "cellStyleXfs", new XAttribute("count", 1),
                new XElement(S + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0))),
            new XElement(S + "cellXfs", new XAttribute("count", 7), Xf(0), Xf(0, true), Xf(3), Xf(4), Xf(164), Xf(165), Xf(166)),
            new XElement(S + "cellStyles", new XAttribute("count", 1),
                new XElement(S + "cellStyle", new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0))));
    }

    // ── docx ──

    private const int PageWidth = 9026;
    private const int BulletList = 1;

    private static XElement Val(string name, object value) => new(W + name, new XAttribute(W + "val", value));

    public static byte[] Word(JsonNode root)
    {
        var body = new XElement(W + "body");
        var title = Clean(Str(root["title"])).Trim();
        if (title.Length > 0)
            body.Add(Paragraph(title, "Title"));
        var lists = BulletList;
        foreach (var block in List(root["blocks"], "blocks").OfType<JsonObject>())
        {
            switch (Str(block["type"]))
            {
                case "heading":
                    var level = int.TryParse(Str(block["level"]), out var n) ? Math.Clamp(n, 1, 3) : 1;
                    body.Add(Paragraph(Str(block["text"]), "Heading" + level));
                    break;
                case "bullets":
                    foreach (var item in List(block["items"], "items"))
                        body.Add(Paragraph(Str(item), null, BulletList));
                    break;
                case "numbers":
                    lists++;
                    foreach (var item in List(block["items"], "items"))
                        body.Add(Paragraph(Str(item), null, lists));
                    break;
                case "table":
                    if (Table(List(block["rows"], "rows")) is { } table)
                        // 표끼리 붙으면 하나로 합쳐지고, 표로 끝나는 문서는 깨진 걸로 친다
                        body.Add(table, new XElement(W + "p"));
                    break;
                default:
                    body.Add(Paragraph(Str(block["text"]), null));
                    break;
            }
        }
        if (!body.HasElements)
            throw new FormatException("빈 서류");
        body.Add(new XElement(W + "sectPr",
            new XElement(W + "pgSz", new XAttribute(W + "w", 11906), new XAttribute(W + "h", 16838)),
            new XElement(W + "pgMar", new[] { "top", "right", "bottom", "left" }.Select(s => new XAttribute(W + s, 1440)),
                new XAttribute(W + "header", 708), new XAttribute(W + "footer", 708), new XAttribute(W + "gutter", 0))));
        const string type = "application/vnd.openxmlformats-officedocument.wordprocessingml.";
        return Zip("document.xml", type + "document.main+xml", "word/",
            [("styles.xml", "styles", type + "styles+xml", WordStyles()), ("numbering.xml", "numbering", type + "numbering+xml", Numbering(lists))],
            new XElement(W + "document", new XAttribute(XNamespace.Xmlns + "w", W), body));
    }

    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex Bold();

    private static XElement Paragraph(string text, string? style, int list = 0, bool bold = false)
    {
        var p = new XElement(W + "p");
        if (style != null || list > 0)
            p.Add(new XElement(W + "pPr", style != null ? Val("pStyle", style) : null,
                list > 0 ? new XElement(W + "numPr", Val("ilvl", 0), Val("numId", list)) : null));
        void Run(string piece, bool strong)
        {
            if (piece.Length == 0)
                return;
            var run = new XElement(W + "r", strong ? new XElement(W + "rPr", new XElement(W + "b")) : null);
            var pieces = piece.Split('\n');
            for (var i = 0; i < pieces.Length; i++)
            {
                if (i > 0)
                    run.Add(new XElement(W + "br"));
                run.Add(new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), pieces[i]));
            }
            p.Add(run);
        }
        text = Clean(text).Replace("\r", "");
        var from = 0;
        foreach (Match m in Bold().Matches(text))
        {
            Run(text[from..m.Index], bold);
            Run(m.Groups[1].Value, true);
            from = m.Index + m.Length;
        }
        Run(text[from..], bold);
        return p;
    }

    private static XElement? Table(JsonArray source)
    {
        var rows = source.Take(MaxRows).Select(r => List(r, "칸").Take(MaxColumns).Select(Str).ToList()).ToList();
        var columns = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        if (columns == 0)
            return null;
        // 글이 긴 열을 넓게
        var weight = Enumerable.Range(0, columns).Select(c => Math.Clamp(rows.Max(r => c < r.Count ? Wide(r[c]) : 0), 6, 40)).ToList();
        var widths = weight.Select(w => PageWidth * w / weight.Sum()).ToList();
        XElement Width(string name, int width) => new(W + name, new XAttribute(W + "w", width), new XAttribute(W + "type", "dxa"));
        return new XElement(W + "tbl",
            new XElement(W + "tblPr", Width("tblW", widths.Sum()),
                new XElement(W + "tblBorders", new[] { "top", "left", "bottom", "right", "insideH", "insideV" }.Select(s =>
                    new XElement(W + s, new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "space", 0), new XAttribute(W + "color", "BFC5DC")))),
                new XElement(W + "tblLayout", new XAttribute(W + "type", "fixed")),
                new XElement(W + "tblCellMar", Width("left", 108), Width("right", 108))),
            new XElement(W + "tblGrid", widths.Select(w => new XElement(W + "gridCol", new XAttribute(W + "w", w)))),
            rows.Select((row, r) => new XElement(W + "tr",
                r == 0 ? new XElement(W + "trPr", new XElement(W + "tblHeader")) : null,
                Enumerable.Range(0, columns).Select(c => new XElement(W + "tc",
                    new XElement(W + "tcPr", Width("tcW", widths[c]),
                        r == 0 ? new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", "DFE4F5")) : null),
                    Paragraph(c < row.Count ? row[c] : "", "TableText", 0, r == 0))))));
    }


    private static XElement WordStyles()
    {
        XElement Style(string id, string name, int size, int before, int after, bool bold, bool center = false, int? outline = null) =>
            new(W + "style", new XAttribute(W + "type", "paragraph"), id == "Normal" ? new XAttribute(W + "default", 1) : null, new XAttribute(W + "styleId", id),
                Val("name", name), id == "Normal" ? null : Val("basedOn", "Normal"),
                new XElement(W + "pPr", outline != null ? new XElement(W + "keepNext") : null,
                    new XElement(W + "spacing", new XAttribute(W + "before", before), new XAttribute(W + "after", after),
                        new XAttribute(W + "line", 276), new XAttribute(W + "lineRule", "auto")),
                    center ? Val("jc", "center") : null, outline != null ? Val("outlineLvl", outline) : null),
                new XElement(W + "rPr", bold ? new XElement(W + "b") : null, Val("sz", size)));
        return new XElement(W + "styles", new XAttribute(XNamespace.Xmlns + "w", W),
            new XElement(W + "docDefaults", new XElement(W + "rPrDefault", new XElement(W + "rPr",
                new XElement(W + "rFonts", new[] { "ascii", "hAnsi", "eastAsia", "cs" }.Select(a => new XAttribute(W + a, Font)))))),
            Style("Normal", "Normal", 21, 0, 120, false),
            Style("Title", "Title", 36, 0, 360, true, true),
            Style("Heading1", "heading 1", 28, 320, 120, true, false, 0),
            Style("Heading2", "heading 2", 24, 240, 80, true, false, 1),
            Style("Heading3", "heading 3", 22, 200, 60, true, false, 2),
            Style("TableText", "Table Text", 20, 40, 40, false));
    }

    /// <summary>1번은 점 목록, 2번부터는 번호 목록 — 목록마다 따로 둬서 1부터 다시 센다</summary>
    private static XElement Numbering(int lists)
    {
        XElement Kind(int id, string format, string text) => new(W + "abstractNum", new XAttribute(W + "abstractNumId", id),
            new XElement(W + "lvl", new XAttribute(W + "ilvl", 0), Val("start", 1), Val("numFmt", format), Val("lvlText", text), Val("lvlJc", "left"),
                new XElement(W + "pPr", new XElement(W + "ind", new XAttribute(W + "left", 720), new XAttribute(W + "hanging", 360)))));
        return new XElement(W + "numbering", new XAttribute(XNamespace.Xmlns + "w", W), Kind(0, "bullet", "•"), Kind(1, "decimal", "%1."),
            Enumerable.Range(1, lists).Select(n => new XElement(W + "num", new XAttribute(W + "numId", n), Val("abstractNumId", n == BulletList ? 0 : 1),
                n == BulletList ? null : new XElement(W + "lvlOverride", new XAttribute(W + "ilvl", 0), Val("startOverride", 1)))));
    }
}
