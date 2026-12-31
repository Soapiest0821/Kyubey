using System.Text.RegularExpressions;

namespace Kyubey.Chat;

/// <summary>
/// "잠깐" · "ㄱㄷ" · "기다려봐" 처럼 기다려 달라고 보낸 말인지 가린다. 맞으면 상대는 내 다음 말까지 입을 다문다.
/// "버스 기다려" · "아주 잠깐" 처럼 딴 뜻일 수 있는 말은 그 말만 보냈을 때만 친다.
/// </summary>
internal static partial class WaitWord
{
    private const string Polite = "(?:요|여|용|욤)?";
    private const string Wait = "(?:기다려|기달려|기달|기둘려|기둘)";

    /// <summary>앞에 딴 말이 있어도 되는 것 — "화장실 갔다 올게 잠만"</summary>
    private const string Strong = "(?:(?:잠깐|잠시)만+" + Polite + "|잠만+" + Polite + "|(?:ㄱㄷ)+ㄹ?"
        + "|" + Wait + @"\s*(?:봐봐|봐|바|줘|줭|주라|주셈|주삼|주세요|줄래\??)" + Polite + ")";

    /// <summary>그 말만 보냈을 때 치는 것</summary>
    private const string Weak = "(?:잠깐|잠시|" + Wait + "라?" + Polite + "|기다리(?:셈|삼|쇼|세요)|대기|웨잇|wait)";

    /// <summary>앞에 붙는 군말 — "아 좀", "5분만", "잠깐만"</summary>
    private const string Filler = @"(?:(?:아|야|어|앗|엇|헐|응|나|좀|쫌|일단|조금만?|잠깐만?|잠시만?|잠만|\d+\s*(?:초|분|시간)만?)(?![가-힣])[\s,.!~…]*)*";

    private const string Tail = @"(?:[^\w?？]|[ㅋㅎㅠㅜㅡ])*$";

    [GeneratedRegex(@"(?:^|(?<![\w])(?<!(?:안|못|왜|계속)\s+))" + Strong + @"(?:\s*" + Strong + ")*" + Tail
        + @"|^\s*" + Filler + Weak + @"(?:[\s,.!~…]*" + Weak + ")*" + Tail, RegexOptions.IgnoreCase)]
    private static partial Regex Asked();

    public static bool Is(string text) => Asked().IsMatch(text.Trim());
}
