using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Llm;

/// <summary>
/// 키마다 마지막으로 던져본 결과 — keys 창에서 🟢🟡🔴⚫ 로 보여준다 (Java 판 KeyHealth, keys.json).
/// 키 값에 붙여서 기억하되 파일엔 해시 앞자리만 적는다. 키 탓이 아닌 실패는 적지 않는다.
/// </summary>
public static class KeyHealth
{
    public enum State { OK, ERROR, LIMIT, DEAD }

    public static string Light(this State state) => state switch
    {
        State.OK => "🟢",
        State.ERROR => "🟡",
        State.LIMIT => "🔴",
        _ => "⚫",
    };

    public sealed record Status(State State, string Reason, long At);

    private sealed class Saved
    {
        [JsonPropertyName("state")] public string? State { get; set; }
        [JsonPropertyName("reason")] public string? Reason { get; set; }
        [JsonPropertyName("at")] public long At { get; set; }
    }

    private static readonly object gate = new();
    private static Dictionary<string, Status>? byHash;

    private static string FilePath => Paths.Json("keys.json");

    internal static void Ok(string key) => Put(key, new Status(State.OK, "성공", Days.NowMs()));

    internal static void Failed(string key, string reason)
    {
        if (StateOf(reason) is { } state)
            Put(key, new Status(state, reason, Days.NowMs()));
    }

    private static State? StateOf(string reason) => reason switch
    {
        "성공" => State.OK,
        "서버 오류" or "응답 없음" => State.ERROR,
        "한도 초과" or "크레딧 부족" => State.LIMIT,
        "키 무효" or "인증 실패" or "권한 없음" => State.DEAD,
        _ => null,
    };

    /// <summary>마지막 결과. 아직 한 번도 안 던져봤으면 null</summary>
    public static Status? Of(string key)
    {
        lock (gate)
            return Load().GetValueOrDefault(Hash(key));
    }

    private static void Put(string key, Status status)
    {
        lock (gate)
        {
            var map = Load();
            map[Hash(key)] = status;
            JsonFiles.Write(FilePath, map.ToDictionary(e => e.Key, e => new Saved { State = e.Value.State.ToString(), Reason = e.Value.Reason, At = e.Value.At }));
        }
    }

    private static Dictionary<string, Status> Load()
    {
        if (byHash != null)
            return byHash;
        byHash = new Dictionary<string, Status>();
        var saved = JsonFiles.Read<Dictionary<string, Saved>>(FilePath);
        if (saved != null)
        {
            foreach (var (hash, entry) in saved)
            {
                // 색깔은 버리고 reason 에서 다시 정한다
                if (entry.Reason != null && StateOf(entry.Reason) is { } state)
                    byHash[hash] = new Status(state, entry.Reason, entry.At);
            }
        }
        return byHash;
    }

    private static string Hash(string key)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim()));
        return Convert.ToHexString(digest, 0, 8).ToLowerInvariant();
    }
}
