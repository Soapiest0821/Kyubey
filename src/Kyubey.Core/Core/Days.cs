namespace Kyubey.Core;

/// <summary>
/// 하루는 자정이 아니라 아침 6시에 바뀐다 (Java 판 TodoStore.DAY_STARTS_AT · today).
/// 새벽까지 깨어 있는 날에도 그날 할 일이 그대로 보이게.
/// </summary>
public static class Days
{
    public const int DayStartsAt = 6;

    /// <summary>지금이 어느 날 몫인지 — 아침 6시 전이면 아직 어제</summary>
    public static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now.AddHours(-DayStartsAt));

    /// <summary>오늘에서 days 날 뒤 아침 6시 (epoch ms)</summary>
    public static long DayStart(int days)
    {
        var date = Today().AddDays(days).ToDateTime(new TimeOnly(DayStartsAt, 0), DateTimeKind.Local);
        return new DateTimeOffset(date).ToUnixTimeMilliseconds();
    }

    public static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>epoch ms → 이 컴퓨터 시각</summary>
    public static DateTime Local(long epochMs) => DateTimeOffset.FromUnixTimeMilliseconds(epochMs).LocalDateTime;

    /// <summary>yyyy-MM-dd (Java LocalDate.toString)</summary>
    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd");
}
