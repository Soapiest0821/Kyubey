using System.IO;
using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 상대랑 나눈 수다를 파일에 남겨둔다 (Java 판 ChatHistory, chat.json). 친 순서 그대로, 언제 했는지까지.
/// 한 줄 늘 때마다 통째로 덮어쓴다 (뒤에서 — LateWriter). 300줄이 넘으면 오래된 것부터 버린다.
/// </summary>
public sealed class ChatHistory
{
    public sealed class Line
    {
        [JsonPropertyName("mine")] public bool Mine { get; set; }
        [JsonPropertyName("text")] public string Text { get; set; } = "";
        /// <summary>언제 한 말인지 (epoch ms)</summary>
        [JsonPropertyName("at")] public long At { get; set; }
        /// <summary>비밀 쪽지로 온 말인지</summary>
        [JsonPropertyName("note")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Note { get; set; }
        [JsonPropertyName("opened")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Opened { get; set; }
        /// <summary>화면에서 지운 줄 — 말풍선만 안 그리고 상대한테는 그대로 들려준다</summary>
        [JsonPropertyName("hidden")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Hidden { get; set; }
        [JsonPropertyName("replyAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long ReplyAt { get; set; }
        [JsonPropertyName("replyMine")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ReplyMine { get; set; }
        [JsonPropertyName("replyNote")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ReplyNote { get; set; }
        [JsonPropertyName("replyText")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? ReplyText { get; set; }
        /// <summary>내가 이 말에 단 반응 이모지</summary>
        [JsonPropertyName("reaction")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Reaction { get; set; }
        /// <summary>상대가 이 말에 하트를 달았는지</summary>
        [JsonPropertyName("heart")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Heart { get; set; }
        [JsonPropertyName("edited")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Edited { get; set; }
        /// <summary>상대가 아직 말하는 중에 끼어든 내 말인지</summary>
        [JsonPropertyName("cutIn")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool CutIn { get; set; }
        /// <summary>사진을 보낸 줄이면 그 파일 자리</summary>
        [JsonPropertyName("image")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Image { get; set; }
        /// <summary>사진을 읽은 설명. null 이면 아직 안 읽음, 빈 글이면 읽었는데 설명을 못 얻음</summary>
        [JsonPropertyName("caption")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Caption { get; set; }
        /// <summary>상대가 웹에서 찾아 보낸 사진이면 찾을 때 쓴 조건</summary>
        [JsonPropertyName("pictureSearch")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PictureSearch { get; set; }

        public Line() { }

        public Line(bool mine, string text, long at)
        {
            Mine = mine;
            Text = text;
            At = at;
        }
    }

    private const int MaxLines = 300;

    private readonly string path;

    public ChatHistory(string path) => this.path = path;

    /// <summary>남은 대화를 친 순서대로. 없거나 깨졌으면 빈 목록. 시각 없는 줄은 지금으로 친다</summary>
    public List<Line> Load()
    {
        LateWriter.Settle(path);
        var loaded = JsonFiles.Read<List<Line>>(path);
        var lines = new List<Line>();
        if (loaded == null)
            return lines;
        foreach (var line in loaded)
        {
            if (line == null || string.IsNullOrWhiteSpace(line.Text))
                continue;
            if (line.At <= 0)
                line.At = Days.NowMs();
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>지금까지 오간 말을 통째로 덮어쓴다. 내용은 지금 굽고, 파일엔 뒤에서 쓴다</summary>
    public void Save(IReadOnlyList<Line> lines)
    {
        var keep = lines.Count <= MaxLines ? lines.ToList() : lines.Skip(lines.Count - MaxLines).ToList();
        LateWriter.WriteJson(path, keep);
    }
}
