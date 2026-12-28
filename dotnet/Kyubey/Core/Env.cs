using System.IO;
using System.Text;

namespace Kyubey.Core;

/// <summary>
/// 프로젝트 옆에 놓인 .env 를 읽는다 (Java 판 kyubey.core.Env 와 같은 규칙: 따옴표 벗기기, export 떼기, # 주석).
/// 한 번 읽어두고 들고 있다가, Rewrite 로 고쳐 쓰면 버리고 다음에 새로 읽는다.
/// </summary>
public static class Env
{
    private const string FileName = ".env";
    private static readonly object gate = new();
    private static Dictionary<string, string>? cached;

    public static IReadOnlyDictionary<string, string> All()
    {
        lock (gate)
            return cached ??= Read();
    }

    public static void Reload()
    {
        lock (gate)
            cached = null;
    }

    /// <summary>한 줄만 꺼낸다. 없거나 빈칸뿐이면 null</summary>
    public static string? Get(string key) =>
        All().TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    /// <summary>
    /// owns 가 맞다고 하는 이름의 줄을 걷어내고 그 자리에 entries 를 차례로 적는다.
    /// 나머지 줄은 순서까지 그대로 둔다. 걷어낸 줄이 없으면 맨 위에 적는다.
    /// </summary>
    public static void Rewrite(Func<string, bool> owns, IEnumerable<KeyValuePair<string, string>> entries)
    {
        lock (gate)
        {
            var file = Path.Combine(Paths.Root, FileName);
            var lines = File.Exists(file) ? File.ReadAllLines(file, Encoding.UTF8).ToList() : new List<string>();
            var fresh = entries.Select(e => e.Key + "=" + e.Value).ToList();

            var output = new List<string>();
            var at = -1;
            foreach (var line in lines)
            {
                var key = KeyOf(line);
                if (key != null && owns(key))
                {
                    if (at < 0)
                        at = output.Count;
                    continue;
                }
                output.Add(line);
            }
            if (at < 0)
            {
                at = 0;
                if (fresh.Count > 0 && output.Count > 0 && !string.IsNullOrWhiteSpace(output[0]))
                    output.Insert(0, "");
            }
            output.InsertRange(at, fresh);

            // Java 판 Files.write 처럼 BOM 없는 UTF-8
            File.WriteAllLines(file, output, new UTF8Encoding(false));
            cached = null;
        }
    }

    private static string? KeyOf(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            return null;
        if (trimmed.StartsWith("export "))
            trimmed = trimmed["export ".Length..].Trim();
        var eq = trimmed.IndexOf('=');
        return eq <= 0 ? null : trimmed[..eq].Trim();
    }

    private static Dictionary<string, string> Read()
    {
        var values = new Dictionary<string, string>();
        var file = Path.Combine(Paths.Root, FileName);
        if (!File.Exists(file))
            return values;
        try
        {
            foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
            {
                var key = KeyOf(line);
                if (key == null)
                    continue;
                var value = line[(line.IndexOf('=') + 1)..].Trim();
                if (value.Length >= 2 &&
                    ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
                    value = value[1..^1];
                values[key] = value;
            }
        }
        catch (IOException)
        {
            // 깨진 .env 는 없는 것과 똑같이 친다
        }
        return values;
    }
}
