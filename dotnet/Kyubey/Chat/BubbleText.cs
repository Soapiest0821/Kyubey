using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Chat;

/// <summary>
/// 말풍선 안의 글자 (Java 판 BubbleText). http(s) 주소는 밑줄 친 조각으로 떼어 누르면 브라우저로 열고,
/// 이모지는 컬러 그림으로 갈아 끼운다. 글자 조각은 .chat-text (주소는 .chat-link) 로 칠한다 —
/// 조상 말풍선(.chat-theirs 같은 것)에 따라 색이 바뀌니 화면에 붙은 뒤 · 테마가 바뀔 때마다 다시 칠한다.
/// </summary>
public sealed partial class BubbleText : FxTextFlow
{
    [GeneratedRegex(@"https?://[A-Za-z0-9\-._~:/?#\[\]@!$&'()*+,;=%]+")]
    private static partial Regex Url();

    private const string Trailing = ".,;:!?'\")]";
    private const double EmojiSize = 18;
    private const double EmojiDrop = 3;

    private readonly List<(Run run, bool link)> runs = new();

    private BubbleText()
    {
        Loaded += (_, _) => Repaint();
        DependencyPropertyDescriptor.FromProperty(Css.SheetProperty, typeof(BubbleText)).AddValueChanged(this, (_, _) => Repaint());
    }

    public static BubbleText Of(string text)
    {
        var flow = new BubbleText();
        var last = 0;
        foreach (Match m in Url().Matches(text))
        {
            var url = TrimTail(m.Value);
            if (url.Length <= "https://".Length)
                continue;
            flow.Add(text[last..m.Index]);
            flow.AddLink(url);
            last = m.Index + url.Length;
        }
        flow.Add(text[last..]);
        return flow;
    }

    /// <summary>"(https://a.com)" · "https://a.com." 에서 닫는 괄호 · 마침표를 떼어낸다 (짝이 맞는 괄호는 남긴다)</summary>
    private static string TrimTail(string url)
    {
        var end = url.Length;
        while (end > 0 && Trailing.Contains(url[end - 1]))
        {
            var c = url[end - 1];
            if (c == ')' && Count(url, '(', end) > Count(url, ')', end) - 1)
                break;
            if (c == ']' && Count(url, '[', end) > Count(url, ']', end) - 1)
                break;
            end--;
        }
        return url[..end];
    }

    private static int Count(string s, char c, int end) => s.Take(end).Count(x => x == c);

    private void Add(string content)
    {
        if (content.Length == 0)
            return;
        foreach (var piece in Emoji.Split(content))
        {
            if (piece.Image != null)
            {
                var view = Emoji.View(piece.Image, EmojiSize);
                view.RenderTransform = new TranslateTransform(0, EmojiDrop);
                Inlines.Add(new InlineUIContainer(view) { BaselineAlignment = BaselineAlignment.Bottom });
                continue;
            }
            var run = new Run(piece.Text);
            runs.Add((run, false));
            Inlines.Add(run);
        }
    }

    private void AddLink(string url)
    {
        var run = new Run(url) { Cursor = Cursors.Hand };
        run.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Browser.Open(url);
        };
        runs.Add((run, true));
        Inlines.Add(run);
    }

    /// <summary>조각들을 지금 자리(조상 말풍선)의 .chat-text · .chat-link 로 칠한다</summary>
    public void Repaint()
    {
        var text = Css.Resolve(this, "chat-text");
        var link = Css.Resolve(this, "chat-text", "chat-link");
        foreach (var (run, isLink) in runs)
        {
            run.ClearValue(TextElement.ForegroundProperty);
            MarkdownView.Paint(run, isLink ? link : text);
        }
    }
}
