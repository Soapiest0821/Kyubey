using System.Globalization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 파트너를 고르고 · 바꾸고 · 끊을 때 상대들 호감도가 어떻게 흔들리는지 (Java 판 PartnerBond 그대로).
/// 셈법은 사용자한테 비밀이다 — 호감도 기록엔 그때 상대 속마음 한마디만 이유로 남긴다.
/// 무슨 일이 있었는지는 흔들린 상대마다 기억(memo.json)에 한 줄씩 남긴다.
/// </summary>
public static class PartnerBond
{
    private const int PickBonus = 20;
    private const int ColdPickDrop = 10;
    private const int BaseDrop = 21;
    private const double KSwitch = 0.65;
    private const double KBreak = 0.3;
    private const double KRebound = 0.35;
    private const double ReturnFactor = 1.25;
    private const int ReboundDays = 15;
    private const long DayMs = 24L * 60 * 60 * 1000;

    /// <summary>상대의 지금 호감도</summary>
    public static int Liking(ChatProfile p) => AffectionOf(p).Load();

    /// <summary>파트너 기록. Partner 가 null 이면 지금 없다. Ex 는 마지막으로 "끊은" 상대</summary>
    public sealed record State(ChatProfile? Partner, long Since, ChatProfile? Ex, long ExSince, long BrokeAt);

    /// <summary>파트너는 작품마다 따로라 기록도 작품마다 본다</summary>
    public static State Of(Settings s, ChatSeries series)
    {
        var b = s.BondOf(series);
        return new(s.PartnerOf(series), b.PartnerSince, ChatProfile.Of(b.ExPartner), b.ExPartnerSince, b.BrokeAt);
    }

    public static void ApplyTo(Settings s, ChatSeries series, State b) => (s.Bonds ??= new())[series.Id] = new Settings.Bond
    {
        Partner = b.Partner?.Id,
        PartnerSince = b.Since,
        ExPartner = b.Ex?.Id,
        ExPartnerSince = b.ExSince,
        BrokeAt = b.BrokeAt,
    };

    /// <summary>before 에서 next 를 파트너로 (null 이면 끊기) 정한다. 호감도를 고쳐 쓰고 새 기록을 돌려준다</summary>
    public static State Change(State before, ChatProfile? next, long now)
    {
        var old = before.Partner;
        if (old == next)
            return before;

        if (old != null)
        {
            var a = AffectionOf(old);
            var value = a.Load();
            var to = value - Drop(value, next == null ? KBreak : KSwitch);
            var inner = to > value ? Relieved : old.IsChild ? "이제 선생님 짝꿍 아니야…? 이부키 뭐 잘못했어?" : next == null ? BreakInner(value) : SwitchInner(value);
            to = Apply(a, value, to, inner);
            a.OpenUntil(Affection.NextDayStart(), to);
            Remember(old, now, (next == null ? "나와의 파트너를 끊음" : "나 대신 " + next.DisplayName + " 을(를) 새 파트너로 정함")
                + " (" + DaysText(before.Since, now) + " 파트너였음)");
        }

        var ex = before.Ex;
        var rebound = old == null && ex != null && next != null && next != ex && before.BrokeAt > 0
            && now - before.BrokeAt <= ReboundDays * DayMs;
        if (rebound)
        {
            var a = AffectionOf(ex!);
            var value = a.Load();
            var to = value - Drop(value, KRebound);
            Apply(a, value, to,
                to > value ? Relieved : ex!.IsChild ? "선생님한테 새 짝꿍이 생겼대. 이부키도 같이 놀고 싶은데." : value >= 30 ? "벌써…? 나는 그렇게 금방 잊히는 사이였구나." : "그래, 나도 이제 기다리지 않을래.");
            Remember(ex!, now, "나와 파트너를 끊은 지 " + Elapsed(before.BrokeAt, now) + " 만에 " + next!.DisplayName
                + " 을(를) 새 파트너로 정함");
        }

        if (next != null)
        {
            var a = AffectionOf(next);
            var value = a.Load();
            var cold = value < 0;
            var bonus = cold ? -ColdPickDrop : PickBonus;
            int to;
            if (old == null && next == ex)
            {
                var back = (int)Math.Floor(value * ReturnFactor + 0.5);
                to = Apply(a, value, back + bonus,
                    next.IsChild ? ChildPick(cold) : cold ? "이제 와서…? 한 번 놓은 손을 다시 잡는다고 다 괜찮아지진 않아." : "돌아올 줄 알았어… 이번엔 놓지 마.");
                Remember(next, now, "파트너를 끊은 지 " + Elapsed(before.BrokeAt, now) + " 만에 다시 나를 파트너로 정함");
            }
            else
            {
                to = Apply(a, value, value + bonus,
                    next.IsChild ? ChildPick(cold) : cold ? "…날 고른 거야? 무슨 속셈인지 모르겠어. 쉽게 마음 열 생각 없어." : PickInner(value));
                Remember(next, now, old == null ? "나를 파트너로 정함" : old.DisplayName + " 대신 나를 새 파트너로 정함");
            }
            a.OpenUntil(Affection.NextDayStart(), to);
        }

        return next == null ? new State(null, 0, old, before.Since, now) : new State(next, now, null, 0, 0);
    }

    /// <summary>Java 의 Math.round (반올림은 +∞ 쪽으로)</summary>
    private static int Drop(int value, double k) => (int)Math.Floor(BaseDrop + value * k + 0.5);

    private const string Relieved = "오히려 홀가분하네.";

    private static int Apply(Affection a, int from, int to, string inner)
    {
        if (to == from)
            return from;
        a.ChangeTo(to, to - from, inner);
        return to;
    }

    private static string ChildPick(bool cold) => cold ? "흥, 이부키 아직 삐졌어." : "와아, 이부키가 선생님 짝꿍이야! 신난다!";

    private static string PickInner(int value) => value >= 60 ? "드디어…! 사실 계속 기다리고 있었어."
        : value >= 20 ? "나를 골라줬다니, 꿈 아니지? 실망시키지 않을게." : "나…? 아직 잘 모르겠지만, 조금 설레.";

    private static string BreakInner(int value) => value >= 60 ? "정말 끝인 거야…? 아직 이렇게 좋아하는데."
        : value >= 0 ? "왜…? 내가 뭘 잘못한 걸까." : "…그래, 어차피 이렇게 될 줄 알았어.";

    private static string SwitchInner(int value) => value >= 60 ? "나보다 그 애가 더 좋았던 거구나… 웃으면서 보내줄 수가 없어."
        : value >= 0 ? "나 말고 다른 애라니. 괜찮은 척은 못 하겠어." : "…상관없어. 원래 나한텐 관심 없었잖아.";

    private static Affection AffectionOf(ChatProfile p) => new(p.PathOf("affection.json"));

    private static void Remember(ChatProfile p, long now, string what)
    {
        var date = Days.Local(now).ToString("M월 d일", CultureInfo.GetCultureInfo("ko-KR"));
        new WorkingMemory(p.PathOf("memo.json")).Append(date + " " + what, null);
    }

    private static string DaysText(long since, long until) => since <= 0 ? "한동안" : Elapsed(since, until) + " 동안";

    private static string Elapsed(long from, long to) => (Math.Max(0, to - from) / DayMs + 1) + "일";
}
