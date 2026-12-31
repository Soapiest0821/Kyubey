using System.Text.RegularExpressions;

namespace Kyubey.Goal;

/// <summary>
/// 목표 맵에 친 말 중 뜻이 하나뿐인 명령 — "보안 끝냈어", "보안 지워줘", "보안을 sec로 바꿔줘", "이거 완료".
/// 칸 이름으로 시작하고 나머지가 통째로 명령일 때만 친다. 조금이라도 애매하면 null — 파트너(LLM)가 알아듣게 넘긴다.
/// </summary>
/// <param name="NodeId">가리킨 칸. null 이면 "이거" — 고른 칸</param>
/// <param name="Title">Rename 일 때 새 이름</param>
internal sealed partial record GoalCommand(GoalCommand.Act What, string? NodeId, string? Title)
{
    public enum Act { Done, Undone, Remove, Rename }

    private const string Open = "[「『\"'“‘]?";
    private const string Close = "[」』\"'”’]?";
    /// <summary>해줘 · 해 줘요 · 해주세요. 안 붙어도 된다</summary>
    private const string Please = @"(?:\s*(?:줘|줘요|줄래|주세요|주라))?";
    private const string End = @"[\s.!~ㅋㅎ]*$";

    [GeneratedRegex(@"^(?:\s*칸)?(?:은|는|이|가|을|를|도)?\s*(?:"
        + @"(?<undone>(?:완료|체크)\s*(?:취소(?:\s*해" + Please + @")?|풀어" + Please + @")|아직\s*(?:안|못)\s*(?:끝났어|끝냈어|했어)요?)"
        + @"|(?<done>(?:다\s*)?(?:끝냈어|끝났어|했어|끝냄|끝남|완료했어|완료됐어)요?|끝|완료|(?:완료|체크)\s*(?:처리\s*)?해" + Please + ")"
        + @"|(?<remove>(?:지워|없애)" + Please + @"|삭제(?:\s*해" + Please + ")?)"
        + ")" + End)]
    private static partial Regex Verb();

    [GeneratedRegex(@"^(?:(?:\s*칸)?(?:의)?\s*이름)?(?:을|를)\s*(?:[「『""'“‘](?<quoted>[^」』""'”’]+)[」』""'”’]|(?<bare>[^\s「『""'“‘]+?))\s*(?:으로|로)\s*(?:바꿔|바꾸어|고쳐|변경\s*해)" + Please + End)]
    private static partial Regex NewName();

    /// <summary>새 이름이 아니라 어떻게 바꿀지를 말한 것 — "영어로", "짧은걸로", "말단으로"</summary>
    [GeneratedRegex("(?:영어|영문|한글|한국어|우리말|일본어|일어|한자|숫자|이모지|대문자|소문자|줄임말|약자|약어|이름|제목|걸|거|것|말|단어|식|쪽|뭐|무엇|말단|할일|완료|목표|자식|부모)$")]
    private static partial Regex Manner();

    [GeneratedRegex(@"^(?:이거|이\s*칸|여기|요거)")]
    private static partial Regex This();

    /// <summary>nodes 는 칸 (id, 이름) 전부. 같은 이름이 둘 이상이면 어느 칸인지 몰라서 null</summary>
    public static GoalCommand? Parse(string text, IEnumerable<(string Id, string Title)> nodes)
    {
        text = text.Trim();
        var found = new List<GoalCommand>();
        foreach (var (id, title) in nodes)
        {
            var name = title.Trim();
            if (name.Length == 0)
                continue;
            var head = Regex.Match(text, "^" + Open + Regex.Escape(name) + Close, RegexOptions.IgnoreCase);
            if (head.Success && Read(text[head.Length..], id) is { } command)
                found.Add(command);
        }
        if (found.Count > 0)
            return found.Count == 1 ? found[0] : null;
        var here = This().Match(text);
        return here.Success ? Read(text[here.Length..], null) : null;
    }

    private static GoalCommand? Read(string rest, string? id)
    {
        var verb = Verb().Match(rest);
        if (verb.Success)
            return new GoalCommand(verb.Groups["undone"].Success ? Act.Undone : verb.Groups["done"].Success ? Act.Done : Act.Remove, id, null);
        var rename = NewName().Match(rest);
        if (!rename.Success)
            return null;
        if (rename.Groups["quoted"].Success)
            return rename.Groups["quoted"].Value.Trim() is { Length: > 0 } quoted ? new GoalCommand(Act.Rename, id, quoted) : null;
        var bare = rename.Groups["bare"].Value;
        return Manner().IsMatch(bare) ? null : new GoalCommand(Act.Rename, id, bare);
    }
}
