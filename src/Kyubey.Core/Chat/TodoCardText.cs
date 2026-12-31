using System.Text.RegularExpressions;
using Kyubey.Core;
using Kyubey.Todo;

namespace Kyubey.Chat;

/// <summary>유우카가 할 일을 적었다고 채팅에 올라오는 카드의 글. 그리는 건 TodoBubble</summary>
public static partial class TodoCardText
{
    public const string Title = "할 일 추가";

    /// <summary>복사 · 답장 · 알림에 쓰이는 글</summary>
    public static string TextOf(IEnumerable<ChatHistory.TodoNote> notes) => Title + "\n" + string.Join("\n", notes.Select(n => n.Content));

    [GeneratedRegex(@"^· (?<what>.+)(?:\n   ⏰ (?<mo>\d+)월 (?<d>\d+)일 (?<h>\d+):(?<mi>\d+)\n   호감도 \+(?<g>\d+) / -(?<l>\d+))?", RegexOptions.Multiline)]
    private static partial Regex OldItem();

    /// <summary>세부사항까지 글로 적던 처음 모양의 카드를 지금 모양으로 바꾼다</summary>
    public static void Upgrade(ChatHistory.Line line)
    {
        if (!line.Todo || line.Todos != null)
            return;
        line.Todos = OldItem().Matches(line.Text.Replace("\r", "")).Select(m =>
        {
            int Part(string name) => int.Parse(m.Groups[name].Value);
            var due = !m.Groups["mo"].Success ? 0
                : TodoDue.Parse($"{Part("mo")}/{Part("d")} {m.Groups["h"].Value}:{m.Groups["mi"].Value}", Days.Local(line.At)) ?? 0;
            return new ChatHistory.TodoNote
            {
                Content = m.Groups["what"].Value.Trim(), Due = due,
                Gain = due == 0 ? 0 : Part("g"), Loss = due == 0 ? 0 : Part("l"),
            };
        }).ToList();
        if (line.Todos.Count > 0)
            line.Text = TextOf(line.Todos);
    }
}
