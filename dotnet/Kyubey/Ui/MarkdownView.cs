using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Ui;

/// <summary>
/// LLM 답 · 패치 노트를 마크다운으로 그리는 뷰 (Java 판 MarkdownView 그대로).
/// 지원: #~### 제목, - / 1. 목록(들여쓰기), &gt; 인용, --- 구분선, ``` 코드블록, `인라인코드`, **굵게**, *기울임*, ~~취소선~~, [글자](링크)
/// 글자 조각마다 style.css 클래스(md-t-p, md-bold …)로 칠한다.
/// </summary>
public sealed partial class MarkdownView : FxScroll
{
    [GeneratedRegex(@"^(#{1,6})\s+(.*)$")] private static partial Regex Heading();
    [GeneratedRegex(@"^(?:-{3,}|\*{3,}|_{3,})$")] private static partial Regex HorizontalRule();
    [GeneratedRegex(@"^>\s?(.*)$")] private static partial Regex Quote();
    [GeneratedRegex(@"^(\s*)[-*+]\s+(.*)$")] private static partial Regex Bullet();
    [GeneratedRegex(@"^(\s*)(\d+)[.)]\s+(.*)$")] private static partial Regex Ordered();

    /// <summary>인라인 서식. 굵게를 기울임보다 먼저 둬야 **x** 가 *x* 로 안 잘린다</summary>
    [GeneratedRegex(@"`([^`]+)`|\*\*(?=\S)(.+?)(?<=\S)\*\*|__(?=\S)(.+?)(?<=\S)__|\*(?=\S)(.+?)(?<=\S)\*|(?<!\w)_(?=\S)(.+?)(?<=\S)_(?!\w)|~~(.+?)~~|\[(.+?)\]\((\S+?)\)")]
    private static partial Regex Inline();

    private const int IndentStep = 16;

    private readonly FxVBox blocks = new(6);
    private int sectionLevel;
    private FxVBox target;

    /// <summary>복사할 때 쓰려고 들고 있는 원문</summary>
    public string Source { get; private set; } = "";

    public MarkdownView() : base(null, "md-view")
    {
        target = blocks;
        Css.Add(blocks, "md-blocks");
        Content = blocks;
        FitToWidth = true;
        MinHeight = 0;
        // 테마가 바뀌면 글자 조각 색도 새로 칠한다 (조각은 CSS 를 직접 못 받아서)
        DependencyPropertyDescriptor.FromProperty(Css.SheetProperty, typeof(MarkdownView))
            .AddValueChanged(this, (_, _) => Rerender());
        Loaded += (_, _) => Rerender();
    }

    /// <summary>화면에 뿌릴 마크다운. 그냥 평문을 넣어도 된다</summary>
    public void SetMarkdown(string? markdown)
    {
        Source = markdown ?? "";
        Rerender();
        ScrollToTop();
    }

    /// <summary>같은 단계 제목마다 칸(md-section)을 나눠 그린다. 이때 --- 는 안 그린다</summary>
    public void SetSectionLevel(int level)
    {
        sectionLevel = level;
        blocks.Spacing = level > 0 ? 12 : 6;
    }

    public void Clear() => SetMarkdown("");

    private void Rerender()
    {
        blocks.Children.Clear();
        target = blocks;
        Render(Source);
    }

    private void Render(string markdown)
    {
        var lines = Regex.Split(markdown, "\r\n|\n|\r");
        var paragraph = new List<string>();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (trimmed.StartsWith("```"))
            {
                Flush(paragraph);
                var code = new System.Text.StringBuilder();
                i++;
                while (i < lines.Length && !lines[i].Trim().StartsWith("```"))
                {
                    code.Append(lines[i]).Append('\n');
                    i++;
                }
                AddCodeBlock(code.ToString());
                continue;
            }
            if (trimmed.Length == 0)
            {
                Flush(paragraph);
                continue;
            }
            if (HorizontalRule().IsMatch(trimmed))
            {
                Flush(paragraph);
                if (sectionLevel == 0)
                    AddRule();
                continue;
            }
            var heading = Heading().Match(trimmed);
            if (heading.Success)
            {
                Flush(paragraph);
                if (sectionLevel > 0 && heading.Groups[1].Length == sectionLevel)
                    OpenSection();
                var level = Math.Min(heading.Groups[1].Length, 3);
                AddFlow(heading.Groups[2].Value, "md-h" + level, "md-t-h" + level);
                continue;
            }
            var quote = Quote().Match(trimmed);
            if (quote.Success)
            {
                Flush(paragraph);
                AddFlow(quote.Groups[1].Value, "md-quote", "md-t-quote");
                continue;
            }
            var bullet = Bullet().Match(line);
            if (bullet.Success)
            {
                Flush(paragraph);
                AddListItem(DepthOf(bullet.Groups[1].Value), "•", bullet.Groups[2].Value);
                continue;
            }
            var ordered = Ordered().Match(line);
            if (ordered.Success)
            {
                Flush(paragraph);
                AddListItem(DepthOf(ordered.Groups[1].Value), ordered.Groups[2].Value + ".", ordered.Groups[3].Value);
                continue;
            }
            paragraph.Add(trimmed);
        }
        Flush(paragraph);
    }

    private void Flush(List<string> paragraph)
    {
        if (paragraph.Count == 0)
            return;
        AddFlow(string.Join(" ", paragraph), "md-p", "md-t-p");
        paragraph.Clear();
    }

    private void OpenSection()
    {
        target = Css.Add(new FxVBox(6), "md-section");
        blocks.Add(target);
    }

    private static int DepthOf(string indent) => indent.Replace("\t", "  ").Length / 2;

    /// <summary>blockClass 는 문단 상자(여백 · 테두리), textClass 는 글자 조각(크기 · 색)</summary>
    private void AddFlow(string text, string blockClass, string textClass)
    {
        var flow = new FxTextFlow();
        var box = Css.Add(new System.Windows.Controls.Border { Child = flow }, blockClass);
        target.Add(box);
        AppendInline(flow, box, text, textClass);
    }

    private void AddListItem(int depth, string marker, string text)
    {
        var bullet = new FxLabel(marker, "md-li-marker") { VerticalAlignment = VerticalAlignment.Top };
        var flow = new FxTextFlow();
        var body = Css.Add(new System.Windows.Controls.Border { Child = flow }, "md-li");
        FxBox.SetGrow(body, true);
        var row = new FxHBox(6, bullet, body) { Alignment = Pos.TopLeft, Padding = new Thickness(depth * IndentStep, 0, 0, 0) };
        target.Add(row);
        AppendInline(flow, body, text, "md-t-li");
    }

    private void AddCodeBlock(string code)
    {
        var block = new FxLabel(code.TrimEnd(), "md-code-block") { WrapText = true, MaxWidth = double.MaxValue };
        target.Add(block);
    }

    private void AddRule() => target.Add(new FxRegion("md-hr") { MaxWidth = double.MaxValue });

    private static void AppendInline(FxTextFlow flow, FrameworkElement box, string text, string textClass)
    {
        // 줄 간격 — 문단 상자(md-p …)의 -fx-line-spacing
        var line = CssValues.Size(Css.Resolve(box, textClass)["-fx-font-size"]) ?? 13;
        if (CssValues.Size(Css.StyleOf(box)["-fx-line-spacing"]) is { } spacing)
        {
            flow.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            flow.LineHeight = line * 1.3 + spacing;
        }
        var last = 0;
        foreach (Match m in Inline().Matches(text))
        {
            AddText(flow, box, text[last..m.Index], textClass, null);
            if (m.Groups[1].Success) AddText(flow, box, m.Groups[1].Value, textClass, "md-code");
            else if (m.Groups[2].Success) AddText(flow, box, m.Groups[2].Value, textClass, "md-bold");
            else if (m.Groups[3].Success) AddText(flow, box, m.Groups[3].Value, textClass, "md-bold");
            else if (m.Groups[4].Success) AddText(flow, box, m.Groups[4].Value, textClass, "md-italic");
            else if (m.Groups[5].Success) AddText(flow, box, m.Groups[5].Value, textClass, "md-italic");
            else if (m.Groups[6].Success) AddText(flow, box, m.Groups[6].Value, textClass, "md-strike");
            else AddLink(flow, box, m.Groups[7].Value, m.Groups[8].Value, textClass);
            last = m.Index + m.Length;
        }
        AddText(flow, box, text[last..], textClass, null);
    }

    private static Run? AddText(FxTextFlow flow, FrameworkElement box, string content, string textClass, string? inlineClass)
    {
        if (content.Length == 0)
            return null;
        var run = new Run(content);
        Paint(run, inlineClass == null ? Css.Resolve(box, textClass) : Css.Resolve(box, textClass, inlineClass));
        flow.Inlines.Add(run);
        return run;
    }

    private static void AddLink(FxTextFlow flow, FrameworkElement box, string label, string url, string textClass)
    {
        var run = AddText(flow, box, label, textClass, "md-link");
        if (run == null)
            return;
        run.Cursor = Cursors.Hand;
        run.MouseLeftButtonUp += (_, _) => Browser.Open(url);
    }

    /// <summary>글자 조각에 CSS 값(-fx-fill · 글꼴 · 밑줄 · 취소선)을 입힌다</summary>
    public static void Paint(TextElement run, CssStyle style)
    {
        if (CssValues.Paint(style["-fx-fill"] ?? style["-fx-text-fill"]) is { } fill)
            run.Foreground = fill;
        if (CssValues.Size(style["-fx-font-size"]) is { } size)
            run.FontSize = size;
        if (CssValues.Weight(style["-fx-font-weight"]) is { } weight)
            run.FontWeight = weight;
        if (style["-fx-font-style"] is { } fs && fs.Contains("italic"))
            run.FontStyle = FontStyles.Italic;
        if (style["-fx-font-family"] is { } family)
            run.FontFamily = FxFonts.Family(family);
        if (run is Inline inline)
        {
            var decorations = new TextDecorationCollection();
            if (style["-fx-underline"] == "true")
                decorations.Add(TextDecorations.Underline);
            if (style["-fx-strikethrough"] == "true")
                decorations.Add(TextDecorations.Strikethrough);
            if (decorations.Count > 0)
                inline.TextDecorations = decorations;
        }
    }
}
