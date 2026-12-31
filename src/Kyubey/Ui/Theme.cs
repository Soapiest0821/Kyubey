using System.Text;
using System.Text.RegularExpressions;

namespace Kyubey.Ui;

/// <summary>
/// 위젯 색 테마 — Java 판 kyubey.ui.Theme 그대로 (settings.json 의 widgetTheme).
///
/// style.css 는 핑크로 짜여 있어서, 테마는 그 핑크 색들을 다른 색으로 바꿔 끼운 사본이다.
/// 그라데이션 테마는 거기에 창 바탕 규칙을 덧붙여 덮어쓴다. 표는 Theme.java 에서 그대로 뽑아 왔다.
/// </summary>
public sealed class Theme
{
    /// <summary>차례로 돌려 칠하는 색 칸 수 — cycle-0 … cycle-5</summary>
    public const int Cycle = 6;
    /// <summary>수다 말풍선에 돌리는 색 칸 수</summary>
    public const int ChatCycle = 12;

    public static string CycleClass(int index) => "cycle-" + (((index % Cycle) + Cycle) % Cycle);
    public static string ChatCycleClass(int index) => "chat-cycle-" + (((index % ChatCycle) + ChatCycle) % ChatCycle);

    /// <summary>settings.json 에 남는 이름</summary>
    public string Id { get; }
    /// <summary>설정 창에 보이는 이름</summary>
    public string Label { get; }
    private readonly Dictionary<string, string> colors;
    private readonly string? extra;
    private readonly Regex? pattern;

    private Theme(string id, string label, Dictionary<string, string> colors, string? extra)
    {
        Id = id;
        Label = label;
        this.colors = colors;
        this.extra = extra;
        // 한 번에 훑어서 바꾼다 — 차례로 바꾸면 바꾼 색이 또 다른 색으로 바뀔 수 있어서
        pattern = colors.Count == 0 ? null
            : new Regex(string.Join("|", colors.Keys.Select(Regex.Escape)), RegexOptions.IgnoreCase);
    }

    public static readonly Theme Pink = new("pink", "핑크", new(), null);
    public static readonly Theme Gray = new("gray", "회색", Remap("255, 181, 217", "206, 209, 216", "255, 105, 160", "112, 119, 134", "154, 96, 125", "104, 110, 122", "122, 85, 102", "64, 70, 82", "#ff69a0", "#707786", "#ff85b3", "#8a909d", "#4a2c3a", "#2d3038", "#7a5566", "#5c616c", "#3a1f2c", "#22252b", "#b32b5e", "#454c5b", "#9b7383", "#868b95", "#c2557f", "#626978", "#d6417f", "#525867", "#c86bd6", "#9da3b0", "#ffe3ef", "#eaecf0", "#fff0f6", "#f4f5f7", "#ffd2e6", "#e2e4e8", "#ffe4f0", "#eceef1", "#e0136f", "#2f3440"), null);
    public static readonly Theme Sky = new("sky", "하늘", Remap("255, 181, 217", "176, 214, 245", "255, 105, 160", "74, 144, 217", "154, 96, 125", "90, 125, 160", "122, 85, 102", "60, 85, 110", "#ff69a0", "#4a90d9", "#ff85b3", "#6aa6e3", "#4a2c3a", "#23384d", "#7a5566", "#50657a", "#3a1f2c", "#182a3c", "#b32b5e", "#2a6aa8", "#9b7383", "#7d8fa3", "#c2557f", "#3d7fc2", "#d6417f", "#3478c0", "#c86bd6", "#7b8fe0", "#ffe3ef", "#e3f0fc", "#fff0f6", "#f0f7fe", "#ffd2e6", "#d2e8ff", "#ffe4f0", "#e4f1ff", "#e0136f", "#1559a8"), null);
    public static readonly Theme Yellow = new("yellow", "노랑", Remap("255, 181, 217", "255, 224, 140", "255, 105, 160", "240, 176, 20", "154, 96, 125", "160, 125, 50", "122, 85, 102", "120, 95, 40", "#ff69a0", "#f5b82e", "#ff85b3", "#f8c95a", "#4a2c3a", "#4a3a1a", "#7a5566", "#7a6640", "#3a1f2c", "#33270d", "#b32b5e", "#a8700a", "#9b7383", "#9b8a63", "#c2557f", "#c98a12", "#d6417f", "#c47f08", "#c86bd6", "#ffa04a", "#ffe3ef", "#fff3cc", "#fff0f6", "#fff9e6", "#ffd2e6", "#ffe9a8", "#ffe4f0", "#fff4d1", "#e0136f", "#d9480f"), """
/* 노란 바탕에 흰 글씨는 안 읽혀서, 노랑을 칠한 자리의 글씨만 진한 갈색으로 */
.chat-theirs, .dialog-button-primary, .llm-mode:selected, .goal-chip:selected,
.goal-chip.goal-chip-done, .goal-chip.goal-chip-done:selected,
.unread-badge, .list-cell:filled:selected, .chat-note {
    -fx-text-fill: #4a3410;
}
.chat-theirs .chat-text {
    -fx-fill: #4a3410;
}
""");
    public static readonly Theme Pastel = new("pastel", "파스텔 그라데이션", Remap("255, 181, 217", "214, 204, 245", "255, 105, 160", "160, 140, 220", "154, 96, 125", "130, 120, 170", "122, 85, 102", "100, 95, 130", "#ff69a0", "#a594e0", "#ff85b3", "#b8aaea", "#4a2c3a", "#3d3a55", "#7a5566", "#6a6788", "#3a1f2c", "#2c2a42", "#b32b5e", "#6f5fb8", "#9b7383", "#8c89a8", "#c2557f", "#8a78d0", "#d6417f", "#7d6ad0", "#c86bd6", "#8fc7ee", "#ffe3ef", "#ece8fb", "#fff0f6", "#f5f3fd", "#ffd2e6", "#e2dcf7", "#ffe4f0", "#ede9fb", "#e0136f", "#c75a4a"), """
.widget-root {
    -fx-background-color: linear-gradient(to bottom right,
        rgba(218, 206, 255, 0.5), rgba(190, 226, 255, 0.5) 50%, rgba(196, 240, 222, 0.5));
}
.dialog-root {
    -fx-background-color: linear-gradient(to bottom right,
        rgba(218, 206, 255, 0.9), rgba(190, 226, 255, 0.9) 50%, rgba(196, 240, 222, 0.9));
}
.dialog-root-drop {
    -fx-background-color: linear-gradient(to bottom right,
        rgba(218, 206, 255, 0.95), rgba(190, 226, 255, 0.95) 50%, rgba(196, 240, 222, 0.95));
}
.notice-root {
    -fx-background-color: linear-gradient(to bottom right,
        rgba(226, 216, 255, 0.96), rgba(204, 232, 255, 0.96) 50%, rgba(208, 244, 228, 0.96));
}
.list-view {
    -fx-background-color: rgba(255, 255, 255, 0.25);
    -fx-border-color: rgba(255, 255, 255, 0.55);
}
""" + CycleCss("#c9f0ee", "#e8f4c2", "#f3d6f0", "#f3e7d3", "#d3daf8", "#fcdfd8") + ChatCycleCss("#fcdfd8", "#f8e3d5", "#f3e7d3", "#f3f1cb", "#e8f4c2", "#c6f2ca",       "#c9f0ee", "#cee6f4", "#d3daf8", "#e4d4f6", "#f3d6f0", "#f8d7e2"));
    public static readonly Theme GrayGradient = new("gray-gradient", "회색 그라데이션", Gray.colors, """
.widget-root {
    -fx-background-color: linear-gradient(to bottom right,
        rgba(232, 234, 239, 0.5), rgba(196, 200, 210, 0.5) 55%, rgba(160, 166, 180, 0.5));
}
.dialog-root {
    -fx-background-color: linear-gradient(to bottom right,
        rgba(232, 234, 239, 0.9), rgba(196, 200, 210, 0.9) 55%, rgba(160, 166, 180, 0.9));
}
.dialog-root-drop {
    -fx-background-color: linear-gradient(to bottom right,
        rgba(232, 234, 239, 0.95), rgba(196, 200, 210, 0.95) 55%, rgba(160, 166, 180, 0.95));
}
.notice-root {
    -fx-background-color: linear-gradient(to bottom right,
        rgba(238, 240, 244, 0.96), rgba(206, 210, 220, 0.96) 55%, rgba(176, 182, 196, 0.96));
}
.list-view {
    -fx-background-color: rgba(255, 255, 255, 0.25);
    -fx-border-color: rgba(255, 255, 255, 0.55);
}
""");


    public static readonly Theme Default = Pink;

    public static readonly IReadOnlyList<Theme> All = new[] { Pink, Gray, Sky, Yellow, Pastel, GrayGradient };

    /// <summary>모르는 이름이나 null 이면 기본(핑크)</summary>
    public static Theme Of(string? id) => All.FirstOrDefault(t => t.Id == id) ?? Default;

    /// <summary>style.css 원본에 이 테마 색을 입힌 사본</summary>
    public string Apply(string css)
    {
        var output = Swap(css);
        return extra == null ? output : output + "\n" + extra;
    }

    /// <summary>style.css 밖에서 쓰는 핑크(코드에 박힌 색)를 이 테마 색으로. "#ff69a0" · "255, 105, 160" 모양이어야 바뀐다</summary>
    public string Swap(string text)
    {
        if (pattern == null)
            return text;
        return pattern.Replace(text, m => colors[m.Value.ToLowerInvariant()]);
    }

    /// <summary>할 일 색 — 테마를 따르면 이 묶음 (Java 판 SettingsDialog.TODO_THEMES)</summary>
    public IReadOnlyList<string> TodoPalette => Id switch
    {
        "yellow" => new[] { "#f2b51e", "#ffcf5c", "#e08a1e", "#c9a227", "#ffb347", "#d98e04" },
        "sky" => new[] { "#4a90d9", "#7cc0f0", "#2f6fb5", "#8fa8f0", "#4fb8cf", "#6a7fd0" },
        "pastel" => new[] { "#9fd88a", "#ffd36e", "#ffa8b8", "#9cc9f0", "#c6aef0", "#ffbf94" },
        "gray" or "gray-gradient" => GrayTodo,
        _ => PinkTodo,
    };

    public static readonly string[] PinkTodo = { "#ff69a0", "#ff9cc2", "#e05a8a", "#c86bd6", "#ffb36b", "#f27a8f" };
    public static readonly string[] GrayTodo = { "#4b505a", "#7a808c", "#5f6b7d", "#9399a4", "#3a3f47", "#6e7480" };

    /// <summary>테마마다 묶인 할 일 색 전부 (예전 설정 옮기기용)</summary>
    public static IEnumerable<IReadOnlyList<string>> AllTodoPalettes => All.Select(t => t.TodoPalette);

    private static Dictionary<string, string> Remap(params string[] pairs)
    {
        var map = new Dictionary<string, string>();
        for (var i = 0; i + 1 < pairs.Length; i += 2)
            map[pairs[i]] = pairs[i + 1];
        return map;
    }

    /// <summary>말풍선 · 목표 칸 · 가지에 돌려 칠하는 cycle-N 규칙</summary>
    private static string CycleCss(params string[] colors)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < colors.Length; i++)
        {
            var c = colors[i];
            sb.Append($$"""
                .chat-theirs.cycle-{{i}} { -fx-background-color: {{c}}; -fx-text-fill: #3d3a55; }
                .chat-theirs.cycle-{{i}} .chat-text { -fx-fill: #3d3a55; }
                .goal-chip.cycle-{{i}} { -fx-background-color: {{c}}; -fx-border-color: derive({{c}}, -18%); }
                .goal-chip.cycle-{{i}}:hover { -fx-background-color: derive({{c}}, 45%); }
                .goal-chip.cycle-{{i}}:selected { -fx-background-color: derive({{c}}, 40%); -fx-border-color: derive({{c}}, -40%); -fx-border-width: 2; -fx-text-fill: #3d3a55; }
                .goal-chip.cycle-{{i}}.goal-chip-done { -fx-background-color: derive({{c}}, -30%); -fx-border-color: derive({{c}}, -45%); -fx-text-fill: white; }
                .goal-chip.cycle-{{i}}.goal-chip-done:hover { -fx-background-color: derive({{c}}, -18%); }
                .goal-chip.cycle-{{i}}.goal-chip-done:selected { -fx-background-color: derive({{c}}, 40%); -fx-border-color: derive({{c}}, -40%); -fx-border-width: 2; -fx-text-fill: #3d3a55; }
                .goal-edge.cycle-{{i}} { -fx-stroke: derive({{c}}, -15%); -fx-stroke-width: 2; }

                """);
        }
        sb.Append(".goal-chip.goal-chip-leaf, .goal-chip.goal-chip-leaf:selected { -fx-border-color: white; -fx-border-width: 2; }\n");
        return sb.ToString();
    }

    /// <summary>수다 말풍선 chat-cycle-N 규칙 — 무지개 차례</summary>
    private static string ChatCycleCss(params string[] colors)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < colors.Length; i++)
        {
            sb.Append($$"""
                .chat-theirs.chat-cycle-{{i}} { -fx-background-color: {{colors[i]}}; -fx-text-fill: #3d3a55; }
                .chat-theirs.chat-cycle-{{i}} .chat-text { -fx-fill: #3d3a55; }
                .chat-theirs.chat-card.chat-cycle-{{i}} { -fx-background-color: derive({{colors[i]}}, 35%); }
                .chat-theirs.chat-card.chat-cycle-{{i}}:hover { -fx-background-color: derive({{colors[i]}}, 10%); }

                """);
        }
        return sb.ToString();
    }
}
