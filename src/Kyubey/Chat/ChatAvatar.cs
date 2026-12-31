using System.Collections.Concurrent;
using System.IO;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Imaging;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 수다 상대의 프로필 사진 (Java 판 ChatAvatar). 얼굴이 잘 나온 그림을 WebPicture 로 따로 받아둔다 (LLM 은 안 탄다).
/// 없으면 바로 받고, 있으면 보름이 지난 뒤로 하루 한 번 10% 확률로 바꾼다. 상대 프사를 오른쪽 클릭하면 바로 바꿀 수도 있다 (Change).
/// 한 번 받은 그림은 다시 안 받는다 (PictureLog).
/// </summary>
public static class ChatAvatar
{
    public sealed class Snapshot
    {
        [JsonPropertyName("path")] public string Path { get; set; } = "";
        [JsonPropertyName("at")] public long At { get; set; }
        [JsonPropertyName("rolledAt")] public long RolledAt { get; set; }
        /// <summary>PictureLog 가 생기기 전에 썼던 그림 주소. 이제 안 는다</summary>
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

    /// <summary>지금 보여주는 작품의 상대들을 다 살핀다. 프사가 바뀔 때마다 onChanged 를 UI 스레드에서 부른다</summary>
    public static void RefreshAll(Action onChanged) => Start(onChanged, Settings.Load().Series.Members.ToArray());

    public static void Refresh(ChatProfile profile, Action onChanged) => Start(onChanged, profile);

    /// <summary>지금 새 프사를 받고 있는지</summary>
    public static bool Busy(ChatProfile profile) => busy.ContainsKey(profile);

    /// <summary>때를 안 따지고 지금 다른 그림으로 바꾼다. 바꿨으면 true, 못 찾았거나 벌써 받는 중이면 false</summary>
    public static Task<bool> Change(ChatProfile profile) => Task.Run(() => Guarded(profile, () => Fetch(profile, Load(profile))));

    /// <summary>PictureLog 를 처음 만들 때 옮겨 담을 예전 주소들</summary>
    internal static IEnumerable<string> OldUsed(ChatProfile profile) => Load(profile).Used;

    /// <summary>한 상대 것은 한 번에 하나만 받는다</summary>
    private static bool Guarded(ChatProfile profile, Func<bool> work)
    {
        if (!busy.TryAdd(profile, true))
            return false;
        try
        {
            return work();
        }
        finally
        {
            busy.TryRemove(profile, out _);
        }
    }

    private static void Start(Action onChanged, params ChatProfile[] profiles)
    {
        var dispatcher = Application.Current.Dispatcher;
        Task.Run(() =>
        {
            foreach (var profile in profiles)
            {
                if (Guarded(profile, () => Update(profile)))
                    dispatcher.BeginInvoke(onChanged);
            }
        });
    }

    private static bool Update(ChatProfile profile)
    {
        var snapshot = Load(profile);
        if (!Roll(snapshot, Days.NowMs()))
            return false;
        Save(profile, snapshot);
        return Fetch(profile, snapshot);
    }

    private static bool Fetch(ChatProfile profile, Snapshot snapshot)
    {
        string? path;
        try
        {
            path = WebPicture.Avatar(profile, profile.PathOf("avatar"));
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
        snapshot.At = Days.NowMs();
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
