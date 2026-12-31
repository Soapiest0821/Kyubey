using System.IO;
using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 상대가 나한테 품은 호감도 (Java 판 Affection, affection.json). 0 에서 시작해 오간 말에 따라 오르내린다.
/// 오르내릴 때마다 상대가 같이 적어 보낸 한마디 이유도 남긴다.
/// 이유를 언제 보여줄지는 설정이 정한다 — 기본은 파트너면 바로, 아니면 오늘(아침 6시부터) 이유는 다음 날 아침에 열린다.
/// </summary>
public sealed class Affection
{
    private const int HistoryMax = 300;
    private const int InnersMax = 3;

    /// <summary>답마다 적어 보낸 속마음 한마디. 호감도가 안 바뀐 턴 것도 남긴다 (사유 목록엔 안 뜬다)</summary>
    public sealed class Inner
    {
        [JsonPropertyName("at")] public long At { get; set; }
        [JsonPropertyName("text")] public string Text { get; set; } = "";
    }

    public sealed class Change
    {
        /// <summary>바뀐 때 (epoch ms). 답에 달려 온 표시면 그 답 첫 말풍선 시각과 같다</summary>
        [JsonPropertyName("at")] public long At { get; set; }
        [JsonPropertyName("delta")] public int Delta { get; set; }
        [JsonPropertyName("value")] public int Value { get; set; }
        [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    }

    public sealed class Snapshot
    {
        [JsonPropertyName("value")] public int Value { get; set; }
        [JsonPropertyName("history")] public List<Change> History { get; set; } = new();
        /// <summary>이때까지(epoch ms)는 오늘 이유도 다 보인다. 0 이면 없다</summary>
        [JsonPropertyName("openUntil")] public long OpenUntil { get; set; }
        /// <summary>최근 속마음 몇 개, 오래된 것부터. 이걸 적기 전 파일이면 null</summary>
        [JsonPropertyName("inners")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Inner>? Inners { get; set; }
        /// <summary>거리를 두는 단계 (0 ~ WaryMax)와 마지막으로 바뀐 때, 사과로 풀린 때. 어린 상대한테만 쌓인다</summary>
        [JsonPropertyName("wary")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Wary { get; set; }
        [JsonPropertyName("waryAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long WaryAt { get; set; }
        [JsonPropertyName("easedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long EasedAt { get; set; }
    }

    public const int WaryMax = 3;
    /// <summary>이만큼 또 안 그러면 한 단계씩 저절로 풀린다</summary>
    private const long WaryFadeMs = 3 * 24 * 60 * 60 * 1000L;

    private readonly string path;
    private readonly List<Change> history = new();
    private readonly List<Inner> inners = new();
    private long openUntil;
    private int wary;
    private long waryAt;
    private long easedAt;

    public Affection(string path) => this.path = path;

    /// <summary>파일이 없거나 깨졌으면 0 — 처음 만난 사이로 친다</summary>
    public int Load()
    {
        if (!File.Exists(path))
            return 0;
        var loaded = JsonFiles.Read<Snapshot>(path);
        history.Clear();
        inners.Clear();
        if (loaded?.History != null)
            history.AddRange(loaded.History);
        if (loaded?.Inners != null)
            inners.AddRange(loaded.Inners);
        else
            foreach (var change in history.TakeLast(InnersMax))
                Remember(change.Reason, change.At);
        openUntil = loaded?.OpenUntil ?? 0;
        wary = Math.Clamp(loaded?.Wary ?? 0, 0, WaryMax);
        waryAt = loaded?.WaryAt ?? 0;
        easedAt = loaded?.EasedAt ?? 0;
        return loaded?.Value ?? 0;
    }

    public void ChangeTo(int value, int delta, string? reason) => ChangeTo(value, delta, reason, Days.NowMs());

    /// <summary>at 에 바뀐 걸로 남긴다</summary>
    public void ChangeTo(int value, int delta, string? reason, long at)
    {
        history.Add(new Change { At = at, Delta = delta, Value = value, Reason = reason?.Trim() ?? "" });
        while (history.Count > HistoryMax)
            history.RemoveAt(0);
        Remember(reason, at);
        Save(value);
    }

    /// <summary>호감도는 value 그대로인 턴의 속마음을 남긴다</summary>
    public void Feel(int value, string? text, long at)
    {
        if (Remember(text, at))
            Save(value);
    }

    private bool Remember(string? text, long at)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        inners.Add(new Inner { At = at, Text = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) });
        while (inners.Count > InnersMax)
            inners.RemoveAt(0);
        return true;
    }

    /// <summary>now 에 거리를 두는 단계 — 0 이면 평소대로</summary>
    public int WaryNow(long now) => wary == 0 ? 0 : (int)Math.Max(0, wary - Math.Max(0, now - waryAt) / WaryFadeMs);

    /// <summary>불편한 말을 들어서 한 단계 더 거리를 둔다</summary>
    public void GrowWary(int value, long now)
    {
        // 답을 못 받아 같은 말로 다시 물어도 한 번만
        if (now <= waryAt)
            return;
        wary = Math.Min(WaryMax, WaryNow(now) + 1);
        waryAt = now;
        Save(value);
    }

    /// <summary>사과를 받아서 한 단계 풀린다. 하루에 한 번만</summary>
    public void EaseWary(int value, long now)
    {
        var level = WaryNow(now);
        if (level == 0 || easedAt >= Days.DayStart(0))
            return;
        wary = level - 1;
        waryAt = easedAt = now;
        Save(value);
    }

    public IReadOnlyList<Inner> Inners => inners.ToList();

    /// <summary>0 으로 되돌린다. 지난 이유도 같이 버린다</summary>
    public void Reset()
    {
        history.Clear();
        inners.Clear();
        wary = 0;
        waryAt = easedAt = 0;
        Save(0);
    }

    /// <summary>값은 두고 기록만 버린다 ("채팅 삭제" 때)</summary>
    public void ClearHistory(int value)
    {
        history.Clear();
        inners.Clear();
        Save(value);
    }

    /// <summary>지금 값이 value 일 때, until 까지는 오늘 이유도 다 보여준다</summary>
    public void OpenUntil(long until, int value)
    {
        openUntil = until;
        Save(value);
    }

    /// <summary>지금 이유를 볼 수 있는 기록만 참. when 은 Settings.LikingReasons</summary>
    public Func<Change, bool> Revealed(bool partner, string? when)
    {
        if (when == Settings.ReasonsNow || partner || Days.NowMs() < openUntil)
            return _ => true;
        var dayStart = Days.DayStart(0);
        return c => c.At < dayStart;
    }

    /// <summary>다음 날 아침 6시 (epoch ms)</summary>
    public static long NextDayStart() => Days.DayStart(1);

    public IReadOnlyList<Change> History => history.ToList();

    public Snapshot SnapshotOf(int value) => new() { Value = value, History = history.ToList(), OpenUntil = openUntil };

    private void Save(int value)
    {
        var snapshot = SnapshotOf(value);
        snapshot.Inners = inners.ToList();
        snapshot.Wary = wary;
        snapshot.WaryAt = waryAt;
        snapshot.EasedAt = easedAt;
        JsonFiles.Write(path, snapshot);
    }

    /// <summary>머리말 숫자 앞 이모지. 높은 쪽부터 — 300 이상 / 0 ~ 299 / -100 ~ -1 / -100 미만</summary>
    public static readonly IReadOnlyList<string> DefaultEmojis = new[] { "💕", "🩷", "💔", "💢" };

    private static readonly int[] tiers = { 300, 0, -100 };

    public static string Emoji(int value, IReadOnlyList<string>? emojis) => EmojiAt(Tier(value), emojis);

    public static int Tier(int value)
    {
        for (var i = 0; i < tiers.Length; i++)
        {
            if (value >= tiers[i])
                return i;
        }
        return tiers.Length;
    }

    public static string EmojiAt(int tier, IReadOnlyList<string>? emojis)
    {
        if (emojis != null && tier < emojis.Count && !string.IsNullOrWhiteSpace(emojis[tier]))
            return emojis[tier].Trim();
        return DefaultEmojis[tier];
    }
}
