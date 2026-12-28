using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 상대가 오래 들고 가는 기억 — 지난 대화에서 추려둔 메모 몇 줄 (Java 판 WorkingMemory, memo.json).
///
/// 줄마다 언제까지 기억할지 꼬리표가 붙는다 — "- [~2026-10-25] 시험 기간임", "- [평생] 이름: 정성호".
/// 날짜가 지난 줄은 읽을 때 지운다. foldedUpTo 는 어디까지 메모에 접어 넣었는지 (epoch ms).
/// </summary>
public sealed partial class WorkingMemory
{
    /// <summary>모델이 꼬리표를 빼먹은 줄은 이만큼만 들고 간다</summary>
    public const int DefaultDays = 7;

    [GeneratedRegex(@"^-?\s*\[\s*(평생|~\s*(?:(\d{4})-)?(\d{1,2})-(\d{1,2}))\s*]\s*(.*)$")]
    private static partial Regex Tag();

    public sealed class Snapshot
    {
        public string Memo = "";
        public long FoldedUpTo;
    }

    private sealed record Entry(string Text, DateOnly? Until, bool Tagged);

    private readonly string path;

    public WorkingMemory(string path) => this.path = path;

    /// <summary>적어둔 메모. 날짜가 지난 줄은 지우고 파일에도 지운 채로 다시 써둔다. 없거나 깨졌으면 빈 메모</summary>
    public Snapshot Load()
    {
        var root = JsonFiles.ReadObject(path);
        if (root == null)
            return new Snapshot();
        var loaded = new Snapshot();
        switch (root["memo"])
        {
            case JsonArray array:
                loaded.Memo = string.Join("\n", array.Select(n => n?.ToString() ?? ""));
                break;
            case JsonValue v when v.TryGetValue(out string? text):
                loaded.Memo = text ?? "";
                break;
        }
        if (root["foldedUpTo"] is JsonValue f && f.TryGetValue(out long folded))
            loaded.FoldedUpTo = folded;
        var kept = Prune(loaded.Memo, DateOnly.FromDateTime(DateTime.Now));
        if (kept != loaded.Memo)
        {
            loaded.Memo = kept;
            Save(kept, loaded.FoldedUpTo);
        }
        return loaded;
    }

    /// <summary>메모 끝에 한 줄 보탠다 (대화 밖에서 생긴 일). until 이 null 이면 평생</summary>
    public void Append(string line, DateOnly? until)
    {
        var saved = Load();
        var memo = saved.Memo.Trim();
        Save((memo.Length == 0 ? "" : memo + "\n") + Format(new Entry(line, until, true)), saved.FoldedUpTo);
    }

    /// <summary>새로 쓴 메모와 거기까지 접어 넣은 시각을 통째로 덮어쓴다</summary>
    public void Save(string memo, long foldedUpTo)
    {
        var snapshot = new JsonObject
        {
            ["memo"] = new JsonArray(Lines(memo).Select(l => (JsonNode?)JsonValue.Create(l)).ToArray()),
            ["foldedUpTo"] = foldedUpTo,
        };
        JsonFiles.Write(path, snapshot);
    }

    /// <summary>today 보다 앞선 날짜가 붙은 줄을 뺀다</summary>
    public static string Prune(string memo, DateOnly today) =>
        string.Join("\n", Lines(memo).Where(line => Parse(line, today).Until is not { } until || until >= today));

    /// <summary>모델이 새로 써준 메모를 저장할 모양으로 — 꼬리표 없는 줄엔 7일 뒤까지, 지난 날짜 줄은 뺀다</summary>
    public static string Stamp(string memo, DateOnly today)
    {
        var output = new List<string>();
        foreach (var line in Lines(memo))
        {
            var entry = Parse(line, today);
            if (!entry.Tagged)
                entry = new Entry(entry.Text, today.AddDays(DefaultDays), true);
            if (entry.Until is { } until && until < today)
                continue;
            output.Add(Format(entry));
        }
        return string.Join("\n", output);
    }

    /// <summary>성격문에 붙여줄 모양 — 지난 줄은 빼고 꼬리표는 떼서 "- 시험 기간임" 처럼</summary>
    public static string Plain(string memo, DateOnly today) =>
        string.Join("\n", Lines(Prune(memo, today)).Select(line => "- " + Parse(line, today).Text));

    private static List<string> Lines(string? memo) =>
        memo == null ? new List<string>() : memo.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private static Entry Parse(string line, DateOnly today)
    {
        var m = Tag().Match(line);
        if (m.Success)
        {
            if (m.Groups[1].Value == "평생")
                return new Entry(m.Groups[5].Value.Trim(), null, true);
            try
            {
                var year = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : today.Year;
                var until = new DateOnly(year, int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value));
                return new Entry(m.Groups[5].Value.Trim(), until, true);
            }
            catch (ArgumentOutOfRangeException)
            {
                // 13월 같은 날짜는 꼬리표가 없던 셈 친다
            }
        }
        var text = line.StartsWith('-') ? line[1..].Trim() : line;
        return new Entry(text, null, false);
    }

    private static string Format(Entry entry) =>
        !entry.Tagged ? "- " + entry.Text : "- [" + (entry.Until is { } u ? "~" + Days.Iso(u) : "평생") + "] " + entry.Text;
}
