using System.IO;
using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 상대가 나한테 품은 호감도 (Java 판 Affection, affection.json). 0 에서 시작해 오간 말에 따라 오르내린다.
/// 오르내릴 때마다 상대가 같이 적어 보낸 한마디 이유도 남긴다.
/// 파트너면 이유가 바로 다 보이고, 아니면 오늘(아침 6시부터) 이유는 다음 날 아침에 열린다.
/// </summary>
public sealed class Affection
{
    private const int HistoryMax = 300;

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
    }

    private readonly string path;
    private readonly List<Change> history = new();
    private long openUntil;

    public Affection(string path) => this.path = path;

    /// <summary>파일이 없거나 깨졌으면 0 — 처음 만난 사이로 친다</summary>
    public int Load()
    {
        if (!File.Exists(path))
            return 0;
        var loaded = JsonFiles.Read<Snapshot>(path);
        history.Clear();
        if (loaded?.History != null)
            history.AddRange(loaded.History);
        openUntil = loaded?.OpenUntil ?? 0;
        return loaded?.Value ?? 0;
    }

    public void ChangeTo(int value, int delta, string? reason) => ChangeTo(value, delta, reason, Days.NowMs());

    /// <summary>at 에 바뀐 걸로 남긴다</summary>
    public void ChangeTo(int value, int delta, string? reason, long at)
    {
        history.Add(new Change { At = at, Delta = delta, Value = value, Reason = reason?.Trim() ?? "" });
        while (history.Count > HistoryMax)
            history.RemoveAt(0);
        Save(value);
    }

    /// <summary>0 으로 되돌린다. 지난 이유도 같이 버린다</summary>
    public void Reset()
    {
        history.Clear();
        Save(0);
    }

    /// <summary>값은 두고 기록만 버린다 ("채팅 삭제" 때)</summary>
    public void ClearHistory(int value)
    {
        history.Clear();
        Save(value);
    }

    /// <summary>지금 값이 value 일 때, until 까지는 오늘 이유도 다 보여준다</summary>
    public void OpenUntil(long until, int value)
    {
        openUntil = until;
        Save(value);
    }

    /// <summary>지금 이유를 볼 수 있는 기록만 참</summary>
    public Func<Change, bool> Revealed(bool partner)
    {
        if (partner || Days.NowMs() < openUntil)
            return _ => true;
        var dayStart = Days.DayStart(0);
        return c => c.At < dayStart;
    }

    /// <summary>다음 날 아침 6시 (epoch ms)</summary>
    public static long NextDayStart() => Days.DayStart(1);

    public IReadOnlyList<Change> History => history.ToList();

    public Snapshot SnapshotOf(int value) => new() { Value = value, History = history.ToList(), OpenUntil = openUntil };

    private void Save(int value) => JsonFiles.Write(path, SnapshotOf(value));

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
