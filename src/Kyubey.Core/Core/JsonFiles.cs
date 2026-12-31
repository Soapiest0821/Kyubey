using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kyubey.Core;

/// <summary>
/// Java 판(Jackson)과 같은 JSON 파일을 읽고 쓰는 곳.
/// 한글은 \uXXXX 로 바꾸지 않고 그대로 적는다 — 손으로 열어 봐도 읽히게.
/// </summary>
public static class JsonFiles
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonDocumentOptions docOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>파일을 T 로 읽는다. 없거나 깨졌으면 null</summary>
    public static T? Read<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path))
                return null;
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(stream, Options);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[json] {path} 를 못 읽었어: {e.Message}");
            return null;
        }
    }

    /// <summary>파일을 통째로 JsonObject 로 읽는다 — 모르는 칸까지 그대로 들고 있다가 되쓸 때. 없으면 null</summary>
    public static JsonObject? ReadObject(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            return JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8), documentOptions: docOptions) as JsonObject;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[json] {path} 를 못 읽었어: {e.Message}");
            return null;
        }
    }

    /// <summary>기록을 하나 썼다 — 동기화가 듣는다. 아무 스레드에서나 온다</summary>
    public static event Action<string>? Written;

    internal static void Tell(string path) => Written?.Invoke(path);

    /// <summary>
    /// 쓴다. 다 쓴 임시 파일을 갈아끼워서, 쓰다 꺼져도 원래 파일이 반토막 나지 않게.
    /// </summary>
    public static void Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var text = value is JsonNode node
                ? node.ToJsonString(Options)
                : JsonSerializer.Serialize(value, Options);
            var temp = path + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
            Tell(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[json] {path} 에 못 썼어: {e.Message}");
        }
    }

    /// <summary>
    /// 이름을 대소문자 안 가리고 찾는 맵으로 읽는다 (Java 판 TreeMap(CASE_INSENSITIVE_ORDER) 와 같다).
    /// 이름 순으로 들고 있어서 훑는 순서도 Java 판과 같다.
    /// </summary>
    public static SortedDictionary<string, T> ReadMap<T>(string path)
    {
        var map = new SortedDictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        var raw = Read<Dictionary<string, T>>(path);
        if (raw != null)
        {
            foreach (var (key, value) in raw)
                map[key] = value;
        }
        return map;
    }

    /// <summary>들고 있던 맵의 내용만 갈아끼운다 (Resolver 가 같은 객체를 들고 있어서)</summary>
    public static void Replace<T>(IDictionary<string, T> target, IDictionary<string, T> fresh)
    {
        target.Clear();
        foreach (var (key, value) in fresh)
            target[key] = value;
    }
}
