using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Notepad;

/// <summary>메모장(↓ 화면)이 적어두는 곳 (Java 판 NotepadStore, notepad.json). 메모 여러 장을 한 파일에</summary>
public sealed class NotepadStore
{
    public static string DefaultPath => Paths.Json("notepad.json");

    /// <summary>메모 한 장. 첫 줄이 곧 목록에 뜨는 이름</summary>
    public sealed class Note
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("text")] public string Text { get; set; } = "";
        /// <summary>마지막으로 고친 때 (epoch ms)</summary>
        [JsonPropertyName("updated")] public long Updated { get; set; }

        /// <summary>목록에 뜨는 이름 — 비어 있지 않은 첫 줄</summary>
        public string Title()
        {
            foreach (var line in Text.Split('\n'))
            {
                if (!string.IsNullOrWhiteSpace(line))
                    return line.Trim();
            }
            return "(빈 메모)";
        }

        public override string ToString() => Title();
    }

    public sealed class Book
    {
        /// <summary>마지막으로 보던 메모 id</summary>
        [JsonPropertyName("current")] public string? Current { get; set; }
        /// <summary>새 메모가 위로 온다</summary>
        [JsonPropertyName("notes")] public List<Note> Notes { get; set; } = new();
    }

    private readonly string path;

    public NotepadStore(string path) => this.path = path;

    public Book Load()
    {
        var book = JsonFiles.Read<Book>(path) ?? new Book();
        book.Notes ??= new List<Note>();
        return book;
    }

    public void Save(Book book) => JsonFiles.Write(path, book);

    public static Note NewNote() => new() { Id = Guid.NewGuid().ToString()[..8], Updated = Days.NowMs() };
}
