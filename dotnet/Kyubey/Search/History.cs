using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Search;

/// <summary>
/// 입력창에 쳐서 실제로 실행한 줄을 남겨둔다 (history.json, Java 판 HistoryManager 와 같은 형식).
/// 같은 줄은 한 줄로 합쳐 두고 쓴 횟수와 마지막 시각만 갱신한다.
/// </summary>
public sealed class History
{
    public sealed class Entry
    {
        [JsonPropertyName("cmd")] public string Cmd { get; set; } = "";
        [JsonPropertyName("count")] public int Count { get; set; }
        /// <summary>마지막으로 쓴 시각 (epoch millis)</summary>
        [JsonPropertyName("last")] public long Last { get; set; }
    }

    private const int MaxEntries = 200;

    private readonly string path;
    /// <summary>줄 → 기록. 넣은 순서를 지킨다 (Java 판 LinkedHashMap)</summary>
    private readonly List<Entry> entries = new();

    public History(string path)
    {
        this.path = path;
        var loaded = JsonFiles.Read<List<Entry>>(path);
        if (loaded == null)
            return;
        foreach (var entry in loaded)
        {
            if (string.IsNullOrWhiteSpace(entry.Cmd))
                continue;
            entries.RemoveAll(e => e.Cmd == entry.Cmd);
            entries.Add(entry);
        }
    }

    private void Save() => JsonFiles.Write(path, entries);

    public void Record(string? raw)
    {
        var cmd = raw?.Trim();
        if (string.IsNullOrEmpty(cmd))
            return;
        var entry = entries.FirstOrDefault(e => e.Cmd == cmd);
        if (entry == null)
        {
            entry = new Entry { Cmd = cmd };
            entries.Add(entry);
        }
        entry.Count++;
        entry.Last = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Prune();
        Save();
    }

    /// <summary>기록 파일이 비어 있으면 top.json 횟수를 밑천으로 깐다 (처음 눌렀는데 빈손이면 고장 같아서)</summary>
    public void SeedFrom(IDictionary<string, Dictionary<string, int>> freq)
    {
        if (entries.Count > 0 || freq.Count == 0)
            return;
        foreach (var (key, counts) in freq)
        {
            var cmd = key.Trim();
            var count = counts.Values.Sum();
            if (cmd.Length == 0 || count <= 0)
                continue;
            entries.Add(new Entry { Cmd = cmd, Count = count });
        }
        if (entries.Count > 0)
        {
            Prune();
            Save();
        }
    }

    /// <summary>최근에 쓴 순. 시각 모르는 줄끼리는 많이 쓴 게 위로</summary>
    public List<Entry> Recent(int limit) =>
        entries.OrderByDescending(e => e.Last).ThenByDescending(e => e.Count).Take(limit).ToList();

    /// <summary>많이 쓴 순. 횟수가 같으면 최근 것이 위로</summary>
    public List<Entry> Frequent(int limit) =>
        entries.OrderByDescending(e => e.Count).ThenByDescending(e => e.Last).Take(limit).ToList();

    private void Prune()
    {
        if (entries.Count <= MaxEntries)
            return;
        var oldest = entries.OrderBy(e => e.Last).Take(entries.Count - MaxEntries).ToHashSet();
        entries.RemoveAll(oldest.Contains);
    }
}
