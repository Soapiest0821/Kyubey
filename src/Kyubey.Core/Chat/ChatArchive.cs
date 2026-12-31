using System.IO;
using Kyubey.Core;

namespace Kyubey.Chat;

/// <summary>
/// "채팅 삭제" 로 지운 대화를 한 폴더에 한 파일씩 모아둔다 (Java 판 ChatArchive, chats_old\).
/// 파일 이름은 지운 시각 (20260928-153012.json), 그때 호감도는 옆에 .affection.json 으로.
/// 여기 들어간 대화는 상대한테 다시 들려주지 않는다 — 보기만 한다.
/// </summary>
public sealed class ChatArchive
{
    public sealed record Entry(string File, List<ChatHistory.Line> Lines, Affection.Snapshot? Affection);

    private const string AffectionSuffix = ".affection.json";

    private readonly string dir;

    public ChatArchive(string dir) => this.dir = dir;

    /// <summary>지우기 직전의 대화를 새 파일로 남긴다. 빈 대화는 건너뛴다. 줄 수를 자르지 않는다</summary>
    public void Save(IReadOnlyList<ChatHistory.Line> lines, Affection.Snapshot? affection)
    {
        if (lines.Count == 0)
            return;
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var file = System.IO.Path.Combine(dir, stamp + ".json");
        for (var n = 2; System.IO.File.Exists(file); n++)
            file = System.IO.Path.Combine(dir, stamp + "-" + n + ".json");
        JsonFiles.Write(file, lines.ToList());
        if (affection != null)
            JsonFiles.Write(AffectionFile(file), affection);
    }

    /// <summary>남겨둔 대화들, 최근에 지운 것부터. 비었거나 못 읽은 파일은 뺀다</summary>
    public List<Entry> List()
    {
        var output = new List<Entry>();
        if (!Directory.Exists(dir))
            return output;
        var files = Directory.GetFiles(dir, "*.json")
            .Where(f => !f.EndsWith(AffectionSuffix))
            .OrderByDescending(f => System.IO.Path.GetFileName(f), StringComparer.Ordinal);
        foreach (var file in files)
        {
            var lines = new ChatHistory(file).Load();
            if (lines.Count > 0)
                lines.ForEach(TodoCardText.Upgrade);
                output.Add(new Entry(file, lines, JsonFiles.Read<Affection.Snapshot>(AffectionFile(file))));
        }
        return output;
    }

    private static string AffectionFile(string chat) => chat[..^".json".Length] + AffectionSuffix;
}
