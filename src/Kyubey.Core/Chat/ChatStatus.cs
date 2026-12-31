using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 수다 상대의 상태 메시지 (Java 판 ChatStatus, status.json). 상대가 직접 쓴다.
/// 쓴 지 3일이 지나기 전엔 안 바꾸고, 지난 뒤로는 하루에 한 번 30% 확률로 새로 쓴다.
/// 아직 한 번도 안 썼으면 바로 쓴다. 실패해도 한 시간이 지나야 다시 부른다.
/// </summary>
public sealed class ChatStatus
{
    public sealed class Snapshot
    {
        [JsonPropertyName("text")] public string Text { get; set; } = "";
        [JsonPropertyName("at")] public long At { get; set; }
        [JsonPropertyName("rolledAt")] public long RolledAt { get; set; }
    }

    private const long Day = 24L * 60 * 60 * 1000;
    private const long Gap = 3 * Day;
    private const long RollEvery = Day;
    private const double Chance = 0.3;
    private const long Retry = 60L * 60 * 1000;

    private readonly string path;
    private Snapshot current;

    public ChatStatus(string path)
    {
        this.path = path;
        Reload();
    }

    /// <summary>파일에서 다시 읽는다 — 다른 기기에서 바뀌었을 때</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(current))]
    public void Reload()
    {
        current = JsonFiles.Read<Snapshot>(path) ?? new Snapshot();
        current.Text ??= "";
    }

    private void Save() => JsonFiles.Write(path, current);

    public string Text => current.Text;

    /// <summary>지금 다시 쓸 차례인지 굴려본다. 굴린 때를 남겨서 같은 날 또 안 굴린다</summary>
    public bool Roll(long now)
    {
        var first = string.IsNullOrWhiteSpace(current.Text);
        if (first ? now - current.RolledAt < Retry : now - current.At < Gap || now - current.RolledAt < RollEvery)
            return false;
        current.RolledAt = now;
        Save();
        return first || Random.Shared.NextDouble() < Chance;
    }

    public void Write(string text, long now)
    {
        current.Text = text;
        current.At = now;
        Save();
    }
}
