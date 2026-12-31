using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// 상대랑 나눈 수다를 파일에 남겨둔다 (Java 판 ChatHistory, chat.json). 친 순서 그대로, 언제 했는지까지.
/// 한 줄 늘 때마다 통째로 덮어쓴다 (뒤에서 — LateWriter). 300줄이 넘으면 오래된 것부터 버린다.
/// </summary>
public sealed class ChatHistory
{
    /// <summary>할 일 카드에 담긴 할 일 하나 — 적을 때의 모습</summary>
    public sealed class TodoNote
    {
        /// <summary>TodoStore.Todo.Id</summary>
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("content")] public string Content { get; set; } = "";
        /// <summary>마감 (epoch ms). 0 이면 없다</summary>
        [JsonPropertyName("due")] public long Due { get; set; }
        [JsonPropertyName("gain")] public int Gain { get; set; }
        [JsonPropertyName("loss")] public int Loss { get; set; }
    }

    public sealed class Line
    {
        /// <summary>줄마다 하나뿐인 이름. 글을 고쳐도 안 바뀐다 — 기기끼리 기록을 맞출 때 이걸로 같은 줄을 알아본다</summary>
        [JsonPropertyName("id")] public string Id { get; set; } = "";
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
        /// <summary>내 답이면 — 상대 말을 이만큼(ms) 안 읽고 있다가 보냈다. 0 이면 길지 않았음</summary>
        [JsonPropertyName("unreadMs")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long UnreadMs { get; set; }
        /// <summary>내 답이면 — 상대 말을 읽고도 이만큼(ms) 답을 안 하다가 보냈다. 0 이면 길지 않았음</summary>
        [JsonPropertyName("ignoredMs")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long IgnoredMs { get; set; }
        /// <summary>사진을 보낸 줄이면 그 파일 자리</summary>
        [JsonPropertyName("image")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Image { get; set; }
        /// <summary>문서를 보낸 줄이면 그 파일 자리 (ChatFile). 읽은 글은 사진처럼 Caption 에</summary>
        [JsonPropertyName("file")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? File { get; set; }
        /// <summary>할 일을 적었다고 위젯이 올린 카드인지. 상대가 한 말이 아니라서 상대한테 들려주지도 않는다</summary>
        [JsonPropertyName("todo")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Todo { get; set; }
        /// <summary>그 카드의 할 일들 — 누르면 세부사항을 보여준다</summary>
        [JsonPropertyName("todos")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<TodoNote>? Todos { get; set; }
        /// <summary>사진 · 문서를 읽은 글. null 이면 아직 안 읽음, 빈 글이면 읽었는데 설명을 못 얻음</summary>
        [JsonPropertyName("caption")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Caption { get; set; }
        /// <summary>상대가 웹에서 찾아 보낸 사진이면 찾을 때 쓴 조건</summary>
        [JsonPropertyName("pictureSearch")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PictureSearch { get; set; }
        /// <summary>그 사진이 원래 올라온 웹 페이지. 이걸 적기 전에 받은 사진이면 null</summary>
        [JsonPropertyName("pictureSource")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PictureSource { get; set; }

        public Line() { }

        public Line(bool mine, string text, long at)
        {
            Id = Guid.NewGuid().ToString("N");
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
        var ids = loaded.Where(l => !string.IsNullOrEmpty(l?.Id)).Select(l => l.Id).ToHashSet();
        foreach (var line in loaded)
        {
            if (line == null || string.IsNullOrWhiteSpace(line.Text))
                continue;
            if (string.IsNullOrEmpty(line.Id))
                line.Id = OldId(line, ids);
            if (line.At <= 0)
                line.At = Days.NowMs();
            TodoCardText.Upgrade(line);
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>
    /// id 없이 적힌 예전 줄의 id. 아직 저장 전이라도 읽을 때마다 같은 게 나오게 내용으로 짓는다.
    /// 똑같은 줄이 또 있으면 차례를 붙여 가른다. 아래에서 시각과 글을 고치기 전에 불러야 한다
    /// </summary>
    private static string OldId(Line line, HashSet<string> taken)
    {
        for (var n = 0; ; n++)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{line.At}|{line.Mine}|{n}|{line.Text}"));
            var id = Convert.ToHexStringLower(hash.AsSpan(0, 16));
            if (taken.Add(id))
                return id;
        }
    }

    /// <summary>지금까지 오간 말을 통째로 덮어쓴다. 내용은 지금 굽고, 파일엔 뒤에서 쓴다</summary>
    public void Save(IReadOnlyList<Line> lines)
    {
        var keep = lines.Count <= MaxLines ? lines.ToList() : lines.Skip(lines.Count - MaxLines).ToList();
        LateWriter.WriteJson(path, keep);
    }
}
