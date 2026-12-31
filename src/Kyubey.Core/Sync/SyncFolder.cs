using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Kyubey.Chat;
using Kyubey.Core;

namespace Kyubey.Sync;

/// <summary>
/// 기록 폴더 하나를 다른 기기와 맞춘다. 저장하는 코드는 이걸 모른다 — 파일을 지난번에 본 것과 견줘 바뀐 것만 변경으로 뽑고 (Capture),
/// 받은 변경은 합쳐서 파일로 되쓴다 (Receive). 서버와 말하는 건 바깥에서 Outgoing · Sent · Receive 로 한다.
///
/// 앱이 옛 내용을 메모리에 든 채 파일을 덮어쓰면, 그새 받은 줄이 지운 것으로 보인다. 그러니 Receive 는 화면 스레드에서
/// 부르고, 돌려받은 파일들을 딴 저장이 끼기 전에 그 자리에서 다시 읽어야 한다.
/// </summary>
public sealed class SyncFolder
{
    private const string WholeCell = "*";
    private const string OrderCell = "*order:";

    private sealed class State
    {
        [JsonPropertyName("replica")] public Replica Replica { get; set; } = new();
        /// <summary>지난번에 파일에서 본 줄들 — 여기 있다가 없어진 것만 지운 것이다</summary>
        [JsonPropertyName("shown")] public Dictionary<string, List<string>> Shown { get; set; } = new();
        /// <summary>합치긴 했는데 아직 파일로 못 쓴 것. 쓰다 꺼져도 다음에 이어 쓴다</summary>
        [JsonPropertyName("dirty")] public HashSet<string> Dirty { get; set; } = new();
    }

    private readonly string root;
    private readonly string statePath;
    private readonly State state;
    /// <summary>합친 걸로 고쳐 쓴 파일들 — TakeWritten 이 거둬 간다</summary>
    private readonly SortedSet<string> written = new(StringComparer.Ordinal);
    /// <summary>다 본 파일의 고친 때와 크기 — 그대로면 다시 안 읽는다</summary>
    private readonly Dictionary<string, (DateTime, long)> looked = new();

    /// <summary>statePath 가 깨져 있으면 던진다 — 빈 걸로 시작하면 내 기록이 전부 새 변경으로 또 나간다</summary>
    public SyncFolder(string root, string statePath)
    {
        this.root = root;
        this.statePath = statePath;
        state = File.Exists(statePath)
            ? JsonSerializer.Deserialize<State>(File.ReadAllText(statePath)) ?? throw new JsonException("빈 상태 파일")
            : new State { Replica = new Replica { Device = Replica.NewDevice() } };
    }

    public string Device => state.Replica.Device;

    /// <summary>아직 안 보낸 내 변경, 만든 순서대로</summary>
    public IReadOnlyList<Change> Outgoing => state.Replica.Outbox;

    /// <summary>at 까지는 서버가 잘 받았다</summary>
    public void Sent(string at)
    {
        state.Replica.Sent(at);
        SaveState();
    }

    /// <summary>파일들에서 새로 바뀐 것을 뽑아 Outgoing 에 담는다. 뽑은 개수</summary>
    public int Capture()
    {
        WriteDirty();
        var before = state.Replica.Outbox.Count;
        foreach (var doc in Files().Union(state.Shown.Keys).ToList())
        {
            if (state.Dirty.Contains(doc) || SyncShape.Of(doc) is not { } shape)
                continue;
            LateWriter.Settle(PathOf(doc));
            var info = new FileInfo(PathOf(doc));
            var mark = info.Exists ? (info.LastWriteTimeUtc, info.Length) : default;
            if (info.Exists && looked.GetValueOrDefault(doc) == mark)
                continue;
            CaptureFile(doc, shape);
            looked[doc] = mark;
        }
        var count = state.Replica.Outbox.Count - before;
        if (count > 0 || !File.Exists(statePath))
            SaveState();
        return count;
    }

    /// <summary>
    /// 지난번 뒤로 고쳐 쓴 파일들을 거둬 간다. 못 썼던 걸 Capture 가 이어 쓰기도 하니 Capture 뒤에도 볼 것
    /// </summary>
    public List<string> TakeWritten()
    {
        var output = written.ToList();
        written.Clear();
        return output;
    }

    /// <summary>다른 기기의 변경을 합친다. 내용이 바뀐 파일들 (기록 폴더 기준) — 메모리에 든 게 있으면 다시 읽을 것</summary>
    public List<string> Receive(IEnumerable<Change> changes)
    {
        Capture();
        return Merge(changes);
    }

    /// <summary>
    /// 막 연결한 새 기기가 첫 기록을 받는다. 이 기기에 처음부터 있던 파일(앱이 깔아 둔 빈 것들)은 변경으로 안 친다 —
    /// 빈 안내문이 나중 것이라고 원래 기기의 것을 덮으면 안 된다
    /// </summary>
    public List<string> Join(IEnumerable<Change> changes) => Merge(changes);

    private List<string> Merge(IEnumerable<Change> changes)
    {
        var touched = new HashSet<string>();
        foreach (var change in changes)
            if (state.Replica.Take(change) && SyncShape.Of(change.Doc) != null)
                touched.Add(change.Doc);
        if (touched.Count == 0)
            return TakeWritten();
        state.Dirty.UnionWith(touched);
        // 합친 것부터 남기고 파일을 쓴다. 거꾸로면 쓰다 꺼졌을 때 남의 변경이 내 것으로 보여 호감도가 두 번 오른다
        SaveState();
        WriteDirty();
        return TakeWritten();
    }

    // ── 파일 → 변경 ──

    private IEnumerable<string> Files()
    {
        if (!Directory.Exists(root))
            return [];
        return Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Where(d => SyncShape.Of(d) != null).Order(StringComparer.Ordinal);
    }

    private string PathOf(string doc) => Path.Combine(root, doc);

    /// <summary>파일 내용. 없거나 깨졌으면 null</summary>
    private JsonNode? ReadFile(string doc)
    {
        var file = PathOf(doc);
        LateWriter.Settle(file);
        try
        {
            return File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void CaptureFile(string doc, SyncShape shape)
    {
        if (doc.EndsWith("/chat.json") && ReadFile(doc) is JsonArray raw && raw.Any(l => l?["id"] == null))
        {
            // id 를 붙이기 전에 적힌 대화 — 붙여서 다시 적는다
            var old = new ChatHistory(PathOf(doc));
            old.Save(old.Load());
        }
        var file = ReadFile(doc);
        var gone = file == null;
        if (file == null)
        {
            if (!shape.GoneIsEmpty || File.Exists(PathOf(doc)) || !Directory.Exists(Path.GetDirectoryName(PathOf(doc))))
                return;
            file = new JsonObject();
            foreach (var list in shape.Lists)
                file[list.Name] = new JsonArray();
        }
        if (shape.Whole)
        {
            CaptureRow(doc, "", new() { [WholeCell] = file }, []);
            return;
        }
        if (file is JsonObject top && !gone)
            CaptureRow(doc, "", top.Where(p => shape.Lists.All(l => l.Name != p.Key) && !shape.Local.Contains(p.Key)).ToDictionary(), shape.Sums);

        var now = new List<string>();
        foreach (var list in shape.Lists)
            if (ListIn(file, list) is { } items)
                CaptureList(doc, shape, list, items, now);
        state.Shown[doc] = now;
    }

    private static JsonArray? ListIn(JsonNode file, ListShape list) =>
        list.Name.Length == 0 ? file as JsonArray : file is JsonObject o ? o[list.Name] as JsonArray ?? new JsonArray() : null;

    private void CaptureList(string doc, SyncShape shape, ListShape list, JsonArray items, List<string> now)
    {
        var rows = state.Replica.Doc(doc);
        var keyed = Keyed(list, items);
        var keys = keyed.Select(k => k.Key).ToHashSet();
        var prefix = list.Name + "/";
        var shown = state.Shown.GetValueOrDefault(doc)?.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList() ?? new();

        // 목록을 통째로 비웠으면 앱이 진작에 밀어낸 옛 줄까지 다 지운다 — 아니면 그게 도로 떠오른다
        var gone = keys.Count == 0 && shown.Count > 0
            ? rows.Where(r => r.Key.StartsWith(prefix, StringComparison.Ordinal) && r.Value.Alive).Select(r => r.Key).ToList()
            : shown.Where(k => !keys.Contains(k)).ToList();
        if (list.Max > 0 && keys.Count >= list.Max)
        {
            // 가득 찬 목록에서 앞쪽이 없어진 건 지운 게 아니라 밀려난 것
            var first = shown.FindIndex(keys.Contains);
            var pushed = (first < 0 ? shown : shown.Take(first)).ToHashSet();
            gone.RemoveAll(pushed.Contains);
        }
        foreach (var key in gone)
            state.Replica.Do(new Change { Doc = doc, Key = key, Drop = true });

        foreach (var (key, item) in keyed)
            CaptureRow(doc, key, item.Where(p => !shape.Local.Contains(p.Key)).ToDictionary(), []);
        now.AddRange(keyed.Select(k => k.Key));

        if (!list.Ordered)
            return;
        var order = keyed.Select(k => k.Key).ToList();
        if (!order.SequenceEqual(Keys(doc, list)))
            CaptureRow(doc, "", new() { [OrderCell + list.Name] = new JsonArray(order.Select(k => (JsonNode?)k).ToArray()) }, [], true);
    }

    /// <summary>줄마다 이름을 붙인다. 이름이 겹치면 (있으면 안 되지만) 차례를 붙여 가른다</summary>
    private static List<(string Key, JsonObject Item)> Keyed(ListShape list, JsonArray items)
    {
        var output = new List<(string, JsonObject)>();
        var used = new HashSet<string>();
        foreach (var item in items.OfType<JsonObject>())
        {
            var id = list.Id != null ? item[list.Id]?.ToString() : null;
            if (string.IsNullOrEmpty(id))
                id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Plain(item))).AsSpan(0, 12));
            var key = list.Name + "/" + id;
            for (var n = 2; !used.Add(key); n++)
                key = list.Name + "/" + id + "#" + n;
            output.Add((key, item));
        }
        return output;
    }

    /// <summary>칸 순서나 빈 칸이 있고 없고에 안 흔들리는 글</summary>
    private static string Plain(JsonObject item) =>
        string.Join("\n", item.Where(p => p.Value != null).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value!.ToJsonString(JsonFiles.Options)));

    /// <summary>아는 것과 견줘 다른 칸만 변경으로. partial 이면 안 적힌 칸은 그대로 둔다</summary>
    private void CaptureRow(string doc, string key, Dictionary<string, JsonNode?> cells, string[] sums, bool partial = false)
    {
        state.Replica.Doc(doc).TryGetValue(key, out var row);
        var born = row is not { Alive: true };
        var set = new Dictionary<string, JsonNode?>();
        var add = new Dictionary<string, long>();
        foreach (var (name, value) in cells)
        {
            if (sums.Contains(name))
            {
                var delta = (value?.GetValue<long>() ?? 0) - (row?.Sums.GetValueOrDefault(name) ?? 0);
                if (delta != 0)
                    add[name] = delta;
                continue;
            }
            var was = born ? null : row!.Cells.GetValueOrDefault(name)?.Value;
            if (!JsonNode.DeepEquals(was, value))
                set[name] = value?.DeepClone();
        }
        if (!born && !partial)
            foreach (var (name, cell) in row!.Cells)
                if (cell.Value != null && !cells.ContainsKey(name) && !name.StartsWith(OrderCell, StringComparison.Ordinal))
                    set[name] = null;
        if (born || set.Count > 0 || add.Count > 0)
            state.Replica.Do(new Change { Doc = doc, Key = key, Born = born, Set = set.Count > 0 ? set : null, Add = add.Count > 0 ? add : null });
    }

    // ── 합친 것 → 파일 ──

    /// <summary>합친 결과로 파일에 있어야 할 줄들, 차례대로</summary>
    private List<string> Keys(string doc, ListShape list)
    {
        var rows = state.Replica.Doc(doc);
        var prefix = list.Name + "/";
        var alive = rows.Where(r => r.Key.StartsWith(prefix, StringComparison.Ordinal) && r.Value.Alive)
            .OrderBy(r => r.Value.Born, StringComparer.Ordinal).Select(r => r.Key).ToList();
        if (list.Max > 0 && alive.Count > list.Max)
        {
            // 밀려난 줄은 조금 더 들고 있는다 — 최근 줄을 지우면 그 자리로 돌아오게. 그보다 오래된 건 잊는다
            foreach (var key in alive.Take(alive.Count - 2 * list.Max))
                rows.Remove(key);
            return alive.TakeLast(list.Max).ToList();
        }
        if (list.Ordered && rows.GetValueOrDefault("")?.Cells.GetValueOrDefault(OrderCell + list.Name)?.Value is JsonArray order)
        {
            var place = new Dictionary<string, int>();
            foreach (var key in order)
                place.TryAdd(key!.ToString(), place.Count);
            alive = alive.OrderBy(k => place.GetValueOrDefault(k, int.MaxValue)).ToList();
        }
        return alive;
    }

    private JsonNode Build(string doc, SyncShape shape, JsonNode? local)
    {
        var rows = state.Replica.Doc(doc);
        var top = rows.GetValueOrDefault("");
        if (shape.Whole)
            return top?.Cells.GetValueOrDefault(WholeCell)?.Value?.DeepClone() ?? new JsonObject();
        JsonObject? file = null;
        if (shape.Lists.All(l => l.Name.Length > 0))
        {
            file = Fill(top, shape, local as JsonObject);
            foreach (var name in shape.Sums)
                file[name] = top?.Sums.GetValueOrDefault(name) ?? 0;
        }
        foreach (var list in shape.Lists)
        {
            var mine = local != null && ListIn(local, list) is { } items ? Keyed(list, items).ToDictionary(k => k.Key, k => k.Item) : new();
            var array = new JsonArray(Keys(doc, list).Select(k => (JsonNode?)Fill(rows[k], shape, mine.GetValueOrDefault(k))).ToArray());
            if (file == null)
                return array;
            file[list.Name] = array;
        }
        return file!;
    }

    private static JsonObject Fill(Replica.Row? row, SyncShape shape, JsonObject? local)
    {
        var output = new JsonObject();
        foreach (var (name, cell) in row?.Cells.OrderBy(c => c.Key, StringComparer.Ordinal) ?? Enumerable.Empty<KeyValuePair<string, Replica.Cell>>())
            if (cell.Value != null && !name.StartsWith(OrderCell, StringComparison.Ordinal))
                output[name] = cell.Value.DeepClone();
        foreach (var name in shape.Local)
            if (local?[name] is { } kept)
                output[name] = kept.DeepClone();
        return output;
    }

    /// <summary>합쳐 두고 못 쓴 파일을 쓴다</summary>
    private void WriteDirty()
    {
        if (state.Dirty.Count == 0)
            return;
        foreach (var doc in state.Dirty.Order(StringComparer.Ordinal).ToList())
        {
            var shape = SyncShape.Of(doc)!;
            var local = ReadFile(doc);
            var file = Build(doc, shape, local);
            try
            {
                if (shape.GoneIsEmpty && shape.Lists.All(l => ListIn(file, l)!.Count == 0))
                    File.Delete(PathOf(doc));
                else
                    Replace(PathOf(doc), file.ToJsonString(JsonFiles.Options));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine("[sync] " + doc + " 에 못 썼어: " + e.Message);
                continue; // 다음에 다시
            }
            state.Dirty.Remove(doc);
            if (shape.Lists.Length > 0)
                state.Shown[doc] = shape.Lists.SelectMany(l => Keys(doc, l)).ToList();
            if (!JsonNode.DeepEquals(local, file))
                written.Add(doc);
        }
        SaveState();
    }

    private void SaveState() => Replace(statePath, JsonSerializer.Serialize(state));

    /// <summary>JsonFiles.Write 와 같지만 못 쓰면 던진다 — 여기서 조용히 넘어가면 기기끼리 어긋난다</summary>
    private static void Replace(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}
