using System.Text.RegularExpressions;
using Kyubey.Llm;
using Kyubey.Todo;

namespace Kyubey.Chat;

/// <summary>
/// 말을 듣고 할 일을 적고 체크해 주는 길 (ChatProfile.KeepsTodos 인 상대만 — 지금은 유우카).
///
/// 적기: 적어 달라는 말일 수 있는 턴에만 성격문에 안내를 붙이고, 상대는 답 끝에 [[할일:내용]] 이나 [[할일:내용|마감|+오를 만큼/-깎일 만큼]] 을 단다. LLM 을 더 부르지 않는다.
/// 고치기 · 빼기: 그런 말일 수 있는 턴에만 (MayEdit) 번호 붙은 목록을 보여주고, 상대는 [[수정:번호|…]] · [[빼기:번호]] 를 단다. 역시 더 부르지 않는다.
/// 체크: 끝냈다는 말일 수 있을 때만 (MayFinish) 답과 따로 LLM 을 짧게 한 번 불러 번호만 받는다. 말투와 섞어 물으면
/// "우유 마셨어" 를 "우유 사기" 로 치는 일이 잦았다. 그래도 틀릴 수 있으니 부르는 쪽이 되돌리기를 띄운다.
/// </summary>
public static partial class ChatTodo
{
    /// <param name="Due">마감 (epoch ms). 0 이면 없다</param>
    /// <param name="Gain">마감을 지키면 오를 호감도 (0 이면 기본). Loss 는 넘기면 깎일 만큼</param>
    /// <param name="Watch">파일을 고치는 일이라 지켜볼 파일을 고르게 할지</param>
    public sealed record Written(string Content, long Due, int Gain, int Loss, bool Watch);

    private const int MaxContent = 60;
    private const int MaxWritten = 5;
    private const int MaxOpen = 30;

    // ── 적기 ──

    [GeneratedRegex(@"할\s*일|투두|to-?do", RegexOptions.IgnoreCase)]
    private static partial Regex Noun();

    [GeneratedRegex(@"(?:적어|써|추가|넣어|등록|기록|기억)\s*(?:해\s*)?(?:줘|주|둬|두|놔|놓|달라|부탁)|추가\s*(?:ㄱ|좀)|까먹지\s*않게|잊지\s*않게|해야\s*(?:돼|되|해|하|할|함|겠|지)")]
    private static partial Regex Ask();

    /// <summary>할 일로 적어 달라는 말일 수 있는지 — 진짜인지는 상대가 가린다. before 는 바로 앞 상대 말 ("할 일에 적어 둘까요?" 에 "응")</summary>
    public static bool MayWrite(string said, string before) =>
        Noun().IsMatch(said) || Ask().IsMatch(said) || Noun().IsMatch(before) && Question(before);

    private const string Guide = """

        [할 일 적기]
        상대가 할 일로 적어 달라고 하면 답 끝에 할 일마다 [[할일:짧은 내용]] 을 달아. 없으면 안 적히니까, 적어 뒀다고 말하려면 꼭 달아.
        - 네가 적어 둘지 물었고 상대가 좋다고 한 거면 달아.
        - 해야 한다고 혼잣말만 한 거면 달지 말고, 적어 둘지 가볍게 물어봐.
        - 이미 적혀 있는 거나 할 일을 보여 달라는 말에는 달지 마.
        - 언제까지인지 말했으면 [[할일:짧은 내용|2027-01-03 18:30|+4/-6]] 처럼 마감과 호감도 폭을 붙여. 날짜만 말했으면 그날 23:59. 말 안 했으면 둘 다 붙이지 마.
        - 호감도 폭은 마감을 지키면 오르고 넘기면 깎일 네 호감도야. 일이 얼마나 힘들고 중요한지 보고 네가 정해. 오를 폭은 1~10, 깎일 폭은 1~20. 쉬운 일은 작게.
        - 오늘 목록에만 적을 수 있어. 내일이나 다른 날에 할 일로 부탁하면 달지 말고 그렇게 말해. 그날"까지" 끝낼 일은 마감을 붙여 적으면 돼.

        """;

    public static string WithGuide(string persona, bool asked) => asked ? persona.TrimEnd() + "\n" + Guide : persona;

    [GeneratedRegex(@"\[\[\s*할\s*일\s*[:：]\s*([^\]|｜]*?)\s*(?:[|｜]\s*([^\]|｜]*?)\s*)?(?:[|｜]\s*([^\]]*?)\s*)?\]\]")]
    private static partial Regex Mark();

    /// <summary>파일을 고치는 일일 것 같은 말 — 지켜볼 파일을 고르라고 권한다</summary>
    [GeneratedRegex(@"보고서|레포트|리포트|자료|문서|서류|파일|원고|논문|기획서|제안서|계획서|이력서|자소서|자기소개서|코드|엑셀|워드|피피티|(?:ppt|xlsx?|docx?|hwp|excel|word)(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex FileWork();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>답에서 할 일 표시를 떼고, 표시마다 적을 것을 written 에 담는다. 부탁한 턴이 아니면 떼기만 한다</summary>
    public static string? Take(string? raw, bool asked, List<Written> written)
    {
        if (raw == null)
            return null;
        if (asked)
        {
            foreach (Match m in Mark().Matches(raw))
            {
                var content = Spaces().Replace(m.Groups[1].Value, " ").Trim();
                if (content.Length is 0 or > MaxContent || written.Count >= MaxWritten || written.Any(w => w.Content == content))
                    continue;
                var due = TodoDue.Parse(m.Groups[2].Value, DateTime.Now) ?? 0;
                var (gain, loss) = due > 0 ? TodoDue.Stake(m.Groups[3].Value) : (0, 0);
                written.Add(new Written(content, due, gain, loss, FileWork().IsMatch(content)));
            }
        }
        return Mark().Replace(raw, "").Trim();
    }

    // ── 고치기 · 빼기 ──

    /// <param name="Index">Open 목록의 자리 (0부터)</param>
    /// <param name="Drop">고치는 게 아니라 빼는 것</param>
    /// <param name="Content">새 내용. null 이면 그대로</param>
    /// <param name="Due">새 마감. null 이면 그대로, 0 이면 없앤다</param>
    /// <param name="Gain">새 호감도 폭. 0 이면 그대로</param>
    public sealed record Edited(int Index, bool Drop, string? Content = null, long? Due = null, int Gain = 0, int Loss = 0);

    [GeneratedRegex(@"바꿔|바꾸|바꿀|변경|고쳐|고치|수정|미뤄|미루|늦춰|늦추|연장|당겨|당기|빼\s*(?:줘|주|줄|드|고|도|버)|빼(?![가-힣])|뺄|지워|지우|지울|삭제|취소|없애|없앨")]
    private static partial Regex Change();

    [GeneratedRegex(@"마감|기한")]
    private static partial Regex DueNoun();

    /// <summary>적어 둔 할 일을 고치거나 빼 달라는 말일 수 있는지. named 는 그 글에 오늘 할 일 이름이 나오는지. 상대가 되물은 말에 답한 거면 물음도 같이 본다</summary>
    public static bool MayEdit(string said, string before, Func<string, bool> named)
    {
        var text = Question(before) ? before + " " + said : said;
        return Change().IsMatch(text) && (Noun().IsMatch(text) || DueNoun().IsMatch(text) || named(text));
    }

    /// <summary>고칠 수 있는 할 일에 번호를 붙여 안내와 함께 붙인다. open 이 비었으면 그대로</summary>
    public static string WithEditGuide(string persona, IReadOnlyList<string> open) => open.Count == 0 ? persona : persona.TrimEnd() + "\n" + """

        [할 일 고치기 · 빼기]
        아직 안 끝낸 오늘 할 일이야:

        """ + string.Join("\n", open.Take(MaxOpen).Select((t, i) => i + 1 + ". " + Spaces().Replace(t, " ").Trim())) + """


        상대가 이 중 하나를 고치거나 빼 달라고 하면, 들어줄 때만 답 끝에 표시를 달아. 없으면 안 바뀌니까, 바꿨다고 말하려면 꼭 달아.
        - 고치기: [[수정:번호|새 내용|새 마감|새 호감도 폭]] — 그대로 둘 칸은 비워. 예: [[수정:2||2027-01-03 18:30|+3/-7]]. 마감을 없애려면 마감 칸에 없음.
        - 빼기: [[빼기:번호]]
        - 들어줄지는 네가 정해. 핑계 같으면 거절하거나 이유를 물어봐도 돼. 네가 적어 준 일의 마감을 미뤄 줄 땐 호감도 폭도 다시 정할 수 있어 (오를 폭 1~10, 깎일 폭 1~20).
        - 어느 걸 말하는지 헷갈리면 달지 말고 물어봐. 이미 적힌 걸 고칠 땐 [[할일]] 로 새로 적지 마.

        """;

    [GeneratedRegex(@"\[\[\s*(수정|빼기)\s*[:：]\s*(\d{1,3})\s*(?:[|｜]([^\]]*))?\]\]")]
    private static partial Regex EditMark();

    /// <summary>답에서 수정 · 빼기 표시를 떼고 edited 에 담는다. count 는 보여준 할 일 개수 — 0 이면 떼기만 한다. 한 할 일은 한 번만</summary>
    public static string? TakeEdits(string? raw, int count, List<Edited> edited)
    {
        if (raw == null)
            return null;
        foreach (Match m in EditMark().Matches(raw))
        {
            var at = int.Parse(m.Groups[2].Value) - 1;
            if (at < 0 || at >= Math.Min(count, MaxOpen) || edited.Any(e => e.Index == at))
                continue;
            if (m.Groups[1].Value == "빼기")
            {
                edited.Add(new Edited(at, true));
                continue;
            }
            var parts = m.Groups[3].Value.Split('|', '｜');
            string Part(int i) => i < parts.Length ? Spaces().Replace(parts[i], " ").Trim() : "";
            var content = Part(0);
            var (gain, loss) = TodoDue.Stake(Part(2));
            edited.Add(new Edited(at, false, content.Length is 0 or > MaxContent ? null : content,
                Part(1) == "없음" ? 0 : TodoDue.Parse(Part(1), DateTime.Now), gain, loss));
        }
        return EditMark().Replace(raw, "").Trim();
    }

    // ── 체크 ──

    [GeneratedRegex(@"[^.!~\n?？]+[.!~?？]*")]
    private static partial Regex Clause();

    /// <summary>끝낸 게 아니거나 오늘 것이 아닌 말</summary>
    [GeneratedRegex(@"어제|그저께|그제|엊그제|지난\s*주|[했갔왔샀았었]어야|[했갔왔샀았었]으면|까먹|품절")]
    private static partial Regex NotDone();

    [GeneratedRegex(@"끝|완료|오운완|[했갔왔샀]음|[함침삼옴씀](?![가-힣])|(?<![가-힣])완(?![가-힣])")]
    private static partial Regex Done();

    [GeneratedRegex(@"^\s*(?:네+|넵|넹|넴|예|응+|웅+|엉|어+|ㅇㅇ+|ㅇㅋ|그럼|그래|맞아|당연하지|물론)(?:요|용)?(?![가-힣])")]
    private static partial Regex Yes();

    /// <summary>다 했냐고 묻는 말</summary>
    [GeneratedRegex(@"끝|마치|다\s*(?:된|하)")]
    private static partial Regex AsksDone();

    private static bool Question(string text) => text.Contains('?') || text.Contains('？');

    /// <summary>끝냈다는 말일 수 있는지 — LLM 을 부르기 전에 공짜로 거른다. 평소 수다는 대부분 여기서 끝난다</summary>
    public static bool MayFinish(string said, string before)
    {
        if (Yes().IsMatch(said) && Question(before) && (AsksDone().IsMatch(before) || before.Any(Past)))
            return true;
        foreach (Match m in Clause().Matches(said))
        {
            var clause = m.Value.Trim();
            if (clause.Length == 0 || Question(clause) || NotDone().IsMatch(clause))
                continue;
            if (Done().IsMatch(clause) || clause.Any(Past))
                return true;
        }
        return false;
    }

    /// <summary>ㅆ 받침이면 대개 지난 일이다 (했 · 갔 · 샀 · 뛰었). 있 · 겠은 뺀다</summary>
    private static bool Past(char c) => c is >= '가' and <= '힣' && (c - '가') % 28 == 20 && c is not ('있' or '겠');

    private const string Picker = """
        사용자가 오늘 직접 마쳤다고 말한 할 일의 번호만 답해. 여러 개면 쉼표로 이어서, 없으면 0.
        예정, 지난날, 후회, 떠보는 말, 일부만 한 것, 남이 한 일, 관련만 있는 말은 0.
        """;

    /// <summary>open 가운데 방금 끝냈다고 말한 것들의 자리 (0부터). LLM 을 부르니 UI 스레드 말고</summary>
    public static List<int> Finished(ILlmClient llm, IReadOnlyList<string> open, string said, string before)
    {
        var list = open.Take(MaxOpen).Select((t, i) => i + 1 + ". " + Spaces().Replace(t, " ").Trim()).ToList();
        var rule = "[할 일]\n" + string.Join("\n", list) + "\n\n" + Picker;
        if (Question(before))
        {
            rule += "\n\n사용자가 물음에 답한 거면 물음과 함께 읽어. 마쳤냐는 물음에 그렇다고만 답했으면 그 물음에 나온 할 일을 마친 거야.";
            said = "[물음] " + Spaces().Replace(before, " ").Trim() + "\n[사용자의 답] " + said;
        }
        return Numbers(llm.Pick(rule, said), list.Count);
    }

    [GeneratedRegex(@"^\s*\d+(?:\s*[,，\s]\s*\d+)*\s*\.?\s*$")]
    private static partial Regex OnlyNumbers();

    /// <summary>번호만 온 답에서 목록에 있는 것만. 딴말이 섞였으면 하나도 안 친다</summary>
    public static List<int> Numbers(string? answer, int count)
    {
        if (answer == null || !OnlyNumbers().IsMatch(answer))
            return new List<int>();
        return Regex.Matches(answer, @"\d+").Select(m => int.TryParse(m.Value, out var n) ? n : 0)
            .Where(n => n >= 1 && n <= count).Select(n => n - 1).Distinct().ToList();
    }

    // ── 파일 지켜보기 ──

    /// <summary>저장이 이만큼 멎어야 다 고친 걸로 보고 묻는다</summary>
    public const long QuietMs = 10 * 60 * 1000L;
    /// <summary>한 할 일을 다시 묻기까지</summary>
    public const long AskAgainMs = 60 * 60 * 1000L;

    /// <summary>다 했는지 물을 때가 됐는지 — 안 본 저장이 있고, 저장이 멎었고, 물은 지 오래됐다</summary>
    public static bool Ripe(long writtenAt, long seen, long asked, long now) =>
        writtenAt > seen && now - writtenAt >= QuietMs && now - asked >= AskAgainMs;

    public static string AskFile(string content) => "선생님, '" + content + "' 파일 고치신 거 봤어요. 이제 다 끝나신 거예요?";
}
