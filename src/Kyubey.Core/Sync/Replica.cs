using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Kyubey.Sync;

/// <summary>
/// 변경 하나 — 기기끼리 주고받는 가장 작은 단위. Doc 은 기록 폴더 기준 파일 이름, Key 는 그 안의 한 줄 ("" 이면 파일 자체).
/// At 은 언제 · 어느 기기에서 (SyncClock). 같은 변경이 두 번 와도 At 으로 알아본다.
/// </summary>
public sealed class Change
{
    [JsonPropertyName("at")] public string At { get; set; } = "";
    [JsonPropertyName("doc")] public string Doc { get; set; } = "";
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    /// <summary>새로 생긴 줄 (지웠다 되살린 것도)</summary>
    [JsonPropertyName("born")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Born { get; set; }
    [JsonPropertyName("drop")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Drop { get; set; }
    /// <summary>바뀐 칸과 새 값. 값이 null 이면 그 칸을 비운 것</summary>
    [JsonPropertyName("set")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, JsonNode?>? Set { get; set; }
    /// <summary>덮어쓰지 않고 더하는 칸 (호감도)</summary>
    [JsonPropertyName("add")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, long>? Add { get; set; }
}

/// <summary>
/// 기기마다 시계가 조금씩 달라도 앞뒤가 뒤집히지 않는 시각 — "밀리초-차례-기기". 글자 순서가 곧 시간 순서다.
/// 받은 변경보다 늘 뒤의 시각을 내줘서, 남의 것을 보고 고친 게 그보다 앞선 것으로 밀리지 않는다.
/// </summary>
public static class SyncClock
{
    public static string Next(string last, string device, long nowMs)
    {
        var (ms, n) = last.Length == 0 ? (0L, 0) : (long.Parse(last[..15]), int.Parse(last[16..22]));
        (ms, n) = nowMs > ms ? (nowMs, 0) : n < 999_999 ? (ms, n + 1) : (ms + 1, 0);
        return $"{ms:D15}-{n:D6}-{device}";
    }

    public static string DeviceOf(string at) => at[23..];

    public static bool IsValid(string? at) =>
        at is { Length: > 23 } && at[15] == '-' && at[22] == '-' && at[..15].All(char.IsAsciiDigit) && at[16..22].All(char.IsAsciiDigit);
}

/// <summary>
/// 한 기기가 아는 기록 전부와, 아직 안 보낸 변경. 변경이 어떤 순서로 섞여 와도 다 받고 나면 모든 기기가 같아진다:
/// 칸은 나중에 고친 쪽이 이기고, 더하는 칸은 다 더하고, 지운 줄은 다시 만들기 전엔 고쳐도 안 살아난다.
/// 한 기기의 변경은 만든 순서대로 와야 한다 (건너뛰면 앞의 것을 이미 본 것으로 친다). 파일은 모른다 — 그건 SyncFolder.
/// </summary>
public sealed class Replica
{
    public sealed class Cell
    {
        [JsonPropertyName("v")] public JsonNode? Value { get; set; }
        [JsonPropertyName("at")] public string At { get; set; } = "";
    }

    public sealed class Row
    {
        [JsonPropertyName("born")] public string Born { get; set; } = "";
        [JsonPropertyName("dropped")] public string Dropped { get; set; } = "";
        [JsonPropertyName("cells")] public Dictionary<string, Cell> Cells { get; set; } = new();
        [JsonPropertyName("sums")] public Dictionary<string, long> Sums { get; set; } = new();

        [JsonIgnore] public bool Alive => string.CompareOrdinal(Born, Dropped) > 0;
    }

    [JsonPropertyName("device")] public string Device { get; set; } = "";
    [JsonPropertyName("clock")] public string Clock { get; set; } = "";
    /// <summary>기기마다 어디까지 받았는지</summary>
    [JsonPropertyName("seen")] public Dictionary<string, string> Seen { get; set; } = new();
    [JsonPropertyName("docs")] public Dictionary<string, Dictionary<string, Row>> Docs { get; set; } = new();
    /// <summary>아직 안 보낸 내 변경, 만든 순서대로</summary>
    [JsonPropertyName("outbox")] public List<Change> Outbox { get; set; } = new();

    public static string NewDevice() => Guid.NewGuid().ToString("N")[..12];

    public Dictionary<string, Row> Doc(string name) => Docs.TryGetValue(name, out var doc) ? doc : Docs[name] = new();

    /// <summary>이 기기에서 한 변경. 시각을 붙여 반영하고 보낼 것에 담는다</summary>
    public void Do(Change change)
    {
        change.At = Clock = SyncClock.Next(Clock, Device, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Merge(change);
        Outbox.Add(change);
    }

    /// <summary>다른 기기의 변경. 내 것이거나 이미 받은 것이면 false</summary>
    public bool Take(Change change)
    {
        if (!SyncClock.IsValid(change.At))
            throw new FormatException("변경의 시각이 이상해: " + change.At);
        var from = SyncClock.DeviceOf(change.At);
        if (from == Device || string.CompareOrdinal(change.At, Seen.GetValueOrDefault(from, "")) <= 0)
            return false;
        Seen[from] = change.At;
        if (string.CompareOrdinal(change.At, Clock) > 0)
            Clock = change.At;
        Merge(change);
        return true;
    }

    /// <summary>at 까지는 잘 보냈다</summary>
    public void Sent(string at) => Outbox.RemoveAll(c => string.CompareOrdinal(c.At, at) <= 0);

    private void Merge(Change change)
    {
        var doc = Doc(change.Doc);
        if (!doc.TryGetValue(change.Key, out var row))
            doc[change.Key] = row = new Row();
        if (change.Drop && string.CompareOrdinal(change.At, row.Dropped) > 0)
        {
            row.Dropped = change.At;
            // 지운 글을 들고 있지 않는다. 되살리는 쪽이 칸을 다 다시 보낸다
            foreach (var (name, cell) in row.Cells.ToList())
                if (string.CompareOrdinal(cell.At, row.Dropped) < 0)
                    row.Cells.Remove(name);
        }
        if (change.Born && string.CompareOrdinal(change.At, row.Born) > 0)
            row.Born = change.At;
        foreach (var (name, value) in change.Set ?? new())
        {
            if (string.CompareOrdinal(change.At, row.Dropped) < 0)
                break;
            if (!row.Cells.TryGetValue(name, out var cell))
                row.Cells[name] = cell = new Cell();
            if (string.CompareOrdinal(change.At, cell.At) <= 0)
                continue;
            cell.Value = value?.DeepClone();
            cell.At = change.At;
        }
        foreach (var (name, delta) in change.Add ?? new())
            row.Sums[name] = row.Sums.GetValueOrDefault(name) + delta;
    }
}
