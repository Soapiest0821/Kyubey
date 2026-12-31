namespace Kyubey.Chat;

/// <summary>사진을 보낸 줄이 상대한테 어떤 글로 들리는지. 그림을 읽고 그리는 건 PC 앱의 ChatImage</summary>
public static class ChatPicture
{
    /// <summary>사진 줄의 글</summary>
    public const string Text = "[사진]";
    public const string Dir = "images";

    /// <summary>상대한테 들려줄 글. 못 읽은 사진은 왔다는 것만. brief 면 문서는 앞부분만</summary>
    public static string Spoken(ChatHistory.Line line, bool brief = false)
    {
        if (line.File != null)
            return ChatFile.Spoken(line, brief);
        if (line.Image == null)
            return line.Text;
        var who = line.Mine ? "상대가" : "내가";
        if (string.IsNullOrWhiteSpace(line.Caption))
            return "[" + who + " 사진을 보냈는데 내용은 안 보임]";
        return "[" + who + " 사진을 보냄: " + line.Caption + "]";
    }
}
