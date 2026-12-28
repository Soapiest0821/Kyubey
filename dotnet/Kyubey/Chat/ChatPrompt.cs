using System.IO;
using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 수다 상대 하나한테 붙인 이름 · 성격문 · 안내문들을 손으로 고쳐 쓴 것 (Java 판 ChatPrompt, prompt.json).
/// 비어 있으면 고친 적이 없다는 뜻이라 기본값이 그대로 간다. 다섯은 따로 센다.
/// </summary>
public sealed class ChatPrompt
{
    public sealed class Snapshot
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("persona")] public string Persona { get; set; } = "";
        [JsonPropertyName("nudge")] public string Nudge { get; set; } = "";
        [JsonPropertyName("todo")] public string Todo { get; set; } = "";
        [JsonPropertyName("praise")] public string Praise { get; set; } = "";
        [JsonPropertyName("greeting")] public string Greeting { get; set; } = "";

        internal Snapshot Normalized()
        {
            Name ??= "";
            Persona ??= "";
            Nudge ??= "";
            Todo ??= "";
            Praise ??= "";
            Greeting ??= "";
            return this;
        }
    }

    private readonly string path;

    public ChatPrompt(string path) => this.path = path;

    /// <summary>고쳐 둔 것. 깨졌으면 빈 것, 아예 없으면(처음 켠 것) 빈 채로 만들어 둔다</summary>
    public Snapshot Load()
    {
        if (!File.Exists(path))
        {
            Save(new Snapshot());
            return new Snapshot();
        }
        return JsonFiles.Read<Snapshot>(path)?.Normalized() ?? new Snapshot();
    }

    /// <summary>고쳐 둔 이름만 슬쩍 본다. 파일이 없어도 만들지 않는다</summary>
    public string PeekName()
    {
        if (!File.Exists(path))
            return "";
        return JsonFiles.Read<Snapshot>(path)?.Name?.Trim() ?? "";
    }

    public void Save(Snapshot snapshot) => JsonFiles.Write(path, snapshot);
}
