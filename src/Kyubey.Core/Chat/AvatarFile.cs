using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>상대마다 지금 쓰는 프사의 기록 (avatar.json). 받고 바꾸는 건 PC 앱의 ChatAvatar</summary>
public static class AvatarFile
{
    public sealed class Snapshot
    {
        [JsonPropertyName("path")] public string Path { get; set; } = "";
        [JsonPropertyName("at")] public long At { get; set; }
        [JsonPropertyName("rolledAt")] public long RolledAt { get; set; }
        /// <summary>PictureLog 가 생기기 전에 썼던 그림 주소. 이제 안 는다</summary>
        [JsonPropertyName("used")] public HashSet<string> Used { get; set; } = new();
    }

    /// <summary>PictureLog 를 처음 만들 때 옮겨 담을 예전 주소들</summary>
    internal static IEnumerable<string> OldUsed(ChatProfile profile) => Load(profile).Used;

    public static Snapshot Load(ChatProfile profile)
    {
        var snapshot = JsonFiles.Read<Snapshot>(profile.PathOf("avatar.json")) ?? new Snapshot();
        snapshot.Path ??= "";
        snapshot.Used ??= new();
        return snapshot;
    }

    public static void Save(ChatProfile profile, Snapshot snapshot) => JsonFiles.Write(profile.PathOf("avatar.json"), snapshot);
}
