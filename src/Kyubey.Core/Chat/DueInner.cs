namespace Kyubey.Chat;

/// <summary>할 일 마감 때문에 호감도가 움직일 때 기록에 남길 유우카 속마음 한마디. 정해둔 말이라 LLM 을 안 부른다</summary>
public static class DueInner
{
    private const int NameMax = 20;

    /// <param name="undone">체크를 풀어서 올랐던 걸 도로 내리는 것</param>
    public static string Of(string content, int delta, bool undone)
    {
        var name = "'" + (content.Length > NameMax ? content[..NameMax] + "…" : content) + "'";
        if (undone)
            return name + " 아직 끝난 게 아니었구나.";
        return name + (delta > 0 ? " 마감 안에 끝내셨네. 역시 하면 하는 분이라니까." : " 마감 넘기셨잖아. 그렇게 말씀드렸는데…");
    }
}
