using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 말하는 방식을 일러두는 기본 프롬프트 (Java 판 BasePrompt, prompt-base.json) — 톡처럼 짧게, 줄바꿈 하나가 말풍선 하나.
/// 상대가 누구든 성격문 뒤에 붙는다. 비어 있으면 Default 가 간다.
/// </summary>
public sealed class BasePrompt
{
    public const string Default = """
        [말투]
        카톡처럼 짧게, 두세 문장. 줄바꿈 하나가 말풍선 하나라 결이 바뀔 때만 바꿔서 1~3줄로. 마크다운 금지.

        """;

    public static string DefaultPath => Paths.Json("prompt-base.json");

    private sealed class Snapshot
    {
        [JsonPropertyName("base")] public string Base { get; set; } = "";
    }

    private readonly string path;
    private string custom;

    public BasePrompt(string path)
    {
        this.path = path;
        Reload();
    }

    /// <summary>파일에서 다시 읽는다 — 다른 기기에서 고쳤을 때</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(custom))]
    public void Reload() => custom = JsonFiles.Read<Snapshot>(path)?.Base ?? "";

    /// <summary>지금 쓰는 기본 프롬프트 — 고쳐 쓴 게 없으면 Default</summary>
    public string Text => string.IsNullOrWhiteSpace(custom) ? Default : custom;

    /// <summary>갈아끼운다. 비우거나 Default 와 같으면 고친 게 없는 것으로</summary>
    public void Set(string? text)
    {
        var trimmed = text?.Trim() ?? "";
        custom = trimmed == Default.Trim() ? "" : trimmed;
        JsonFiles.Write(path, new Snapshot { Base = custom });
    }
}
