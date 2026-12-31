using System.Globalization;
using System.Text.RegularExpressions;
using Kyubey.Core;

namespace Kyubey.Todo;

/// <summary>
/// 할 일의 마감 — 글자를 시각으로 읽고, 지켰는지 넘겼는지에 따라 호감도가 얼마나 움직일지 정한다.
/// 여기서는 셈만 한다. 적는 건 TodoPane, 상대 호감도를 고치는 건 MainWindow.
/// </summary>
public static partial class TodoDue
{
    /// <summary>유우카가 정하지 않았을 때, 마감 안에 끝내면 오르는 만큼</summary>
    public const int Kept = 3;
    /// <summary>유우카가 정하지 않았을 때, 마감을 넘기면 깎이는 만큼</summary>
    public const int Missed = 5;
    /// <summary>유우카가 정할 수 있는 가장 큰 폭 — 지켰을 때와 넘겼을 때. 파일에 손으로 더 크게 적은 건 그대로 따른다</summary>
    public const int GainMax = 10;
    public const int LossMax = 20;

    /// <summary>마감을 지키면 오를 만큼. 유우카가 적어 준 일에만 걸린다 — 직접 적은 일은 0</summary>
    public static int Gain(TodoStore.Todo todo) => !todo.FromYuuka ? 0 : todo.Gain > 0 ? todo.Gain : Kept;

    /// <summary>마감을 넘기면 깎일 만큼. 직접 적은 일은 0</summary>
    public static int Loss(TodoStore.Todo todo) => !todo.FromYuuka ? 0 : todo.Loss > 0 ? todo.Loss : Missed;

    [GeneratedRegex(@"^\s*[+＋]?\s*(\d{1,3})\s*[/,／]\s*[-−–]?\s*(\d{1,3})\s*$")]
    private static partial Regex StakeForm();

    /// <summary>유우카가 적은 "+4/-6" 을 1 ~ GainMax / 1 ~ LossMax 로. 못 읽으면 (0, 0) — 기본대로</summary>
    public static (int Gain, int Loss) Stake(string? text)
    {
        var m = StakeForm().Match(text ?? "");
        return m.Success
            ? (Math.Clamp(int.Parse(m.Groups[1].Value), 1, GainMax), Math.Clamp(int.Parse(m.Groups[2].Value), 1, LossMax))
            : (0, 0);
    }

    public const string Example = "18:30 · 내일 9:00 · 1/3 18:30";

    [GeneratedRegex(@"^(?:(?<rel>오늘|내일|모레)|(?:(?<y>\d{4})\s*[-./년]\s*)?(?<mo>\d{1,2})\s*[-./월]\s*(?<d>\d{1,2})\s*일?)?\s*(?:(?<ap>오전|오후)?\s*(?<h>\d{1,2})\s*(?::\s*(?<mi>\d{2})|시(?:\s*(?<mi>\d{1,2})\s*분|\s*(?<half>반))?))?\s*(?:까지)?$")]
    private static partial Regex Form();

    /// <summary>
    /// "18:30" · "오후 6시 반" · "내일 9:00" · "1/3 18:30" · "2027-01-03 18:30" 을 epoch ms 로. 못 읽거나 이미 지난 때면 null.
    /// 시각만 있으면 다음에 올 그 시각, 날짜만 있으면 그날 23:59
    /// </summary>
    public static long? Parse(string? text, DateTime now)
    {
        var m = Form().Match(text?.Trim() ?? "");
        if (!m.Success)
            return null;
        var relative = m.Groups["rel"].Success;
        var dated = m.Groups["mo"].Success;
        var timed = m.Groups["h"].Success;
        if (!relative && !dated && !timed)
            return null;

        int hour = 23, minute = 59;
        if (timed)
        {
            hour = Number(m, "h");
            minute = m.Groups["half"].Success ? 30 : m.Groups["mi"].Success ? Number(m, "mi") : 0;
            if (m.Groups["ap"].Success)
            {
                if (hour is < 1 or > 12)
                    return null;
                hour = hour % 12 + (m.Groups["ap"].Value == "오후" ? 12 : 0);
            }
            if (minute > 59 || hour > 24 || hour == 24 && minute > 0)
                return null;
        }

        var date = now.Date;
        if (relative)
            date = date.AddDays(m.Groups["rel"].Value switch { "내일" => 1, "모레" => 2, _ => 0 });
        else if (dated)
        {
            var year = m.Groups["y"].Success ? Number(m, "y") : now.Year;
            int month = Number(m, "mo"), day = Number(m, "d");
            if (!Exists(year, month, day))
                return null;
            date = new DateTime(year, month, day);
            // 해를 안 적었는데 벌써 지난 날이면 내년
            if (!m.Groups["y"].Success && date < now.Date)
            {
                if (!Exists(year + 1, month, day))
                    return null;
                date = new DateTime(year + 1, month, day);
            }
        }
        var at = date.AddHours(hour).AddMinutes(minute);
        if (!relative && !dated && at <= now)
            at = at.AddDays(1);
        if (at <= now)
            return null;
        return new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Local)).ToUnixTimeMilliseconds();
    }

    private static int Number(Match m, string group) => int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

    private static bool Exists(int year, int month, int day) =>
        year is >= 1970 and <= 9998 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);

    [GeneratedRegex(@"^(?<what>.*\S)\s+~\s*(?<due>[^~]+)$")]
    private static partial Regex Tail();

    /// <summary>"보고서 쓰기 ~18:30" 을 내용과 마감으로 가른다. 끝이 마감으로 안 읽히면 통째로 내용</summary>
    public static (string Content, long Due) Split(string text, DateTime now)
    {
        var m = Tail().Match(text);
        return m.Success && Parse(m.Groups["due"].Value, now) is { } due ? (m.Groups["what"].Value, due) : (text, 0);
    }

    /// <summary>오늘이면 "18:30", 내일이면 "내일 09:00", 그 밖엔 "1/3 18:30" (해가 다르면 해까지)</summary>
    public static string Text(long due, DateTime now)
    {
        var at = Days.Local(due);
        var time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (at.Date == now.Date)
            return time;
        if (at.Date == now.Date.AddDays(1))
            return "내일 " + time;
        return at.ToString(at.Year == now.Year ? "M'/'d" : "yyyy'/'M'/'d", CultureInfo.InvariantCulture) + " " + time;
    }

    /// <summary>"1월 3일 18:30" — 채팅처럼 나중에 다시 볼 데에 적을 때. "내일" 은 하루만 지나도 틀리니까</summary>
    public static string DateText(long due) => Days.Local(due).ToString("M'월 'd'일 'HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// 지금 이 할 일 때문에 호감도가 움직여야 할 만큼. 0 이면 그대로 둔다.
    /// 마감 하나에 한 번만 셈한다 — 체크를 풀면 올랐던 만큼 도로 내리고, 한 번 넘긴 마감은 나중에 끝내도 그대로다
    /// </summary>
    public static int Change(TodoStore.Todo todo, long now)
    {
        if (todo.DueAt == 0 || todo.Liking < 0)
            return 0;
        var done = todo.Done || todo.DoneOn != null;
        if (todo.Liking > 0)
            return done ? 0 : -todo.Liking;
        if (now > todo.DueAt)
            return -Loss(todo);
        return done ? Gain(todo) : 0;
    }
}
