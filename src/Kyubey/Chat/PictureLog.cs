using System.Text.RegularExpressions;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 웹에서 한 번 받은 그림의 목록 (pictures.json). 프사든 보내는 사진이든, 어느 상대든 여기 있는 그림은 다시 안 받는다.
/// 대화를 지우거나 앱을 껐다 켜도 남는다. 여러 스레드에서 불러도 된다.
/// </summary>
internal static partial class PictureLog
{
    private static readonly object gate = new();
    private static readonly string path = Paths.Json("pictures.json");
    private static HashSet<string>? seen;

    /// <summary>세이프부루 그림 파일 — 원본과 줄인 것(sample_)의 주소가 달라도 해시는 같다</summary>
    [GeneratedRegex(@"^https?://(?:[\w-]+\.)*safebooru\.org/.*?/(?:sample_)?([0-9a-f]{32,40})\.\w+(?:\?.*)?$")]
    private static partial Regex ArtFile();

    /// <summary>같은 그림이면 같은 글이 나오게. 위키미디어는 주소 뒤에 ?utm_… 을 붙여 주니 물음표부터는 뗀다</summary>
    private static string Key(string url)
    {
        var m = ArtFile().Match(url);
        return m.Success ? "safebooru:" + m.Groups[1].Value : url.Split('?')[0];
    }

    /// <summary>받은 적 있는 그림인지. source 는 그림이 올라온 페이지 — 주소를 안 적던 때 받은 사진을 알아본다</summary>
    public static bool Has(string url, string? source)
    {
        lock (gate)
            return Seen.Contains(Key(url)) || (source != null && Seen.Contains(source));
    }

    /// <summary>받기 전에 찜한다. 벌써 받았거나 딴 데서 받는 중이면 false</summary>
    public static bool Claim(string url)
    {
        lock (gate)
            return Seen.Add(Key(url));
    }

    /// <summary>찜한 걸 못 받았을 때 푼다</summary>
    public static void Release(string url)
    {
        lock (gate)
            Seen.Remove(Key(url));
    }

    public static void Save()
    {
        lock (gate)
            JsonFiles.Write(path, Seen);
    }

    private static HashSet<string> Seen => seen ??= JsonFiles.Read<HashSet<string>>(path) ?? FromOldFiles();

    /// <summary>이 목록이 없던 때의 기록에서 — 썼던 프사 주소와, 대화에 남은 사진의 출처</summary>
    private static HashSet<string> FromOldFiles()
    {
        var found = new HashSet<string>();
        foreach (var profile in ChatProfile.All)
        {
            found.UnionWith(ChatAvatar.OldUsed(profile).Select(Key));
            foreach (var line in new ChatHistory(profile.PathOf("chat.json")).Load())
                if (line.PictureSource != null)
                    found.Add(line.PictureSource);
        }
        return found;
    }
}
