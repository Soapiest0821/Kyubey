using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 내가 언제 들렀고 언제 수다를 읽었는지 (Java 판 Presence, presence.json). 상대가 먼저 말을 걸 때 이걸 보고 말을 고른다.
/// readAt 수다 화면을 마지막으로 본 때, focusAt 위젯이 마지막으로 포커스를 받은 때, talkedAt 마지막 줄이 실제로 붙은 때,
/// nudgedAt 마지막으로 먼저 말을 건 때, todoNaggedOn 할 일을 재촉한 날, clearedAt 대화를 지운 때, silenceRolledTo 조용한 시간을 굴려본 데까지,
/// waitingAt 상대가 먼저 건 말에 내 답을 기다리기 시작한 때 (0 이면 안 기다림), stungAt 읽씹으로 호감도를 깎은 기다림 (waitingAt 값),
/// waitReadAt 기다리는 말을 처음 읽은 때 (0 이면 아직 안 읽음), ignoredNudges 먼저 건 말이 연달아 씹힌 횟수.
/// </summary>
public sealed class Presence
{
    public sealed class Snapshot
    {
        [JsonPropertyName("readAt")] public long ReadAt { get; set; }
        [JsonPropertyName("focusAt")] public long FocusAt { get; set; }
        [JsonPropertyName("talkedAt")] public long TalkedAt { get; set; }
        [JsonPropertyName("nudgedAt")] public long NudgedAt { get; set; }
        [JsonPropertyName("todoNaggedOn")] public string TodoNaggedOn { get; set; } = "";
        [JsonPropertyName("clearedAt")] public long ClearedAt { get; set; }
        [JsonPropertyName("silenceRolledTo")] public long SilenceRolledTo { get; set; }
        [JsonPropertyName("waitingAt")] public long WaitingAt { get; set; }
        [JsonPropertyName("waitReadAt")] public long WaitReadAt { get; set; }
        [JsonPropertyName("stungAt")] public long StungAt { get; set; }
        [JsonPropertyName("ignoredNudges")] public int IgnoredNudges { get; set; }
    }

    private readonly string path;

    public Presence(string path) => this.path = path;

    public Snapshot Load()
    {
        LateWriter.Settle(path);
        var snapshot = JsonFiles.Read<Snapshot>(path) ?? new Snapshot();
        snapshot.TodoNaggedOn ??= "";
        return snapshot;
    }

    public void Save(Snapshot snapshot) => LateWriter.WriteJson(path, snapshot);
}
