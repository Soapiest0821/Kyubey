using System.Collections.Concurrent;
using System.IO;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Imaging;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 수다 상대의 프로필 사진 (Java 판 ChatAvatar). 얼굴이 잘 나온 그림을 WebPicture 로 따로 받아둔다 (LLM 은 안 탄다).
/// 없으면 바로 받고, 있으면 보름이 지난 뒤로 하루 한 번 10% 확률로 바꾼다. 전에 썼던 그림은 다시 안 쓴다.
/// </summary>
public static class ChatAvatar
{
    public sealed class Snapshot
    {
        [JsonPropertyName("path")] public string Path { get; set; } = "";
        [JsonPropertyName("at")] public long At { get; set; }
        [JsonPropertyName("rolledAt")] public long RolledAt { get; set; }
        [JsonPropertyName("used")] public HashSet<string> Used { get; set; } = new();
    }

    private const long Day = 24L * 60 * 60 * 1000;
    private const long Gap = 15 * Day;
    private const long RollEvery = Day;
    private const double Chance = 0.1;
    private const long Retry = 60L * 60 * 1000;

    private static readonly ConcurrentDictionary<ChatProfile, bool> busy = new();

    /// <summary>이 상대의 프사. 아직 없으면 null</summary>
    public static BitmapSource? Image(ChatProfile profile) => ProfileCard.Picture(Load(profile).Path);

    /// <summary>넷 다 살핀다. 프사가 바뀔 때마다 onChanged 를 UI 스레드에서 부른다</summary>
    public static void RefreshAll(Action onChanged) => Start(onChanged, ChatProfile.All.ToArray());

    public static void Refresh(ChatProfile profile, Action onChanged) => Start(onChanged, profile);

    private static void Start(Action onChanged, params ChatProfile[] profiles)
    {
        var dispatcher = Application.Current.Dispatcher;
        Task.Run(() =>
        {
            foreach (var profile in profiles)
            {
                if (!busy.TryAdd(profile, true))
                    continue;
                try
                {
                    if (Update(profile))
                        dispatcher.BeginInvoke(onChanged);
                }
                finally
                {
                    busy.TryRemove(profile, out _);
                }
            }
        });
    }

    private static bool Update(ChatProfile profile)
    {
        var snapshot = Load(profile);
        var now = Days.NowMs();
        if (!Roll(snapshot, now))
            return false;
        Save(profile, snapshot);
        var sent = new HashSet<string>(snapshot.Used);
        string? path;
        try
        {
            path = WebPicture.Avatar(profile, profile.PathOf("avatar"), sent);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[chat] 프사 받기 실패: " + e.Message);
            return false;
        }
        if (path == null)
            return false;
        var old = snapshot.Path;
        snapshot.Path = path;
        snapshot.At = now;
        snapshot.Used = sent;
        Save(profile, snapshot);
        if (!string.IsNullOrWhiteSpace(old))
            ChatImage.Delete(old);
        return true;
    }

    private static bool Roll(Snapshot snapshot, long now)
    {
        var first = string.IsNullOrWhiteSpace(snapshot.Path) || !File.Exists(Paths.Resolve(snapshot.Path));
        if (first ? now - snapshot.RolledAt < Retry : now - snapshot.At < Gap || now - snapshot.RolledAt < RollEvery)
            return false;
        snapshot.RolledAt = now;
        return first || Random.Shared.NextDouble() < Chance;
    }

    private static Snapshot Load(ChatProfile profile)
    {
        var snapshot = JsonFiles.Read<Snapshot>(profile.PathOf("avatar.json")) ?? new Snapshot();
        snapshot.Path ??= "";
        snapshot.Used ??= new();
        return snapshot;
    }

    private static void Save(ChatProfile profile, Snapshot snapshot) => JsonFiles.Write(profile.PathOf("avatar.json"), snapshot);
}
