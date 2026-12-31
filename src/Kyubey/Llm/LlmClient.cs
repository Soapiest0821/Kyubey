namespace Kyubey.Llm;

/// <summary>답변 모드 — 화면의 스위치가 고른다</summary>
public enum LlmMode
{
    /// <summary>기본값. 모델이 생각할 시간을 그대로 준다</summary>
    Normal,
    /// <summary>생각을 줄이고 빨리 답한다</summary>
    Fast,
    /// <summary>거의 생각하지 않는다 — 제일 싸고 빠르다. 모델은 Fast 와 같다</summary>
    Minimal,
}

public static class LlmModeExtensions
{
    public static string Label(this LlmMode mode) => mode == LlmMode.Normal ? "일반" : "빠른";
}

/// <summary>오간 말 한 줄. Mine 이 true 면 내가 한 말</summary>
public sealed record LlmMessage(bool Mine, string Text);

/// <summary>
/// LLM 백엔드 (Java 판 LlmClient). 네트워크를 타는 건 전부 막고 기다리는 호출이라 UI 스레드에서 부르면 안 된다 (Task.Run).
/// 실패는 화면에 그대로 띄울 수 있는 말로 던진다.
/// </summary>
public interface ILlmClient
{
    bool IsReady { get; }

    /// <summary>.env 를 새로 읽는다</summary>
    void Reload();

    string UnavailableReason { get; }

    string ModelName(LlmMode mode);

    string Ask(string prompt, LlmMode mode);

    /// <summary>그림 속 글자를 읽는다 (OCR). 글자가 없으면 빈 문자열</summary>
    string Ocr(byte[] png);

    /// <summary>사진 한 장을 짧은 설명 글로. 빈 문자열은 "설명을 못 얻는다" — 다시 해봐야 소용없다</summary>
    string DescribeImage(byte[] jpeg);

    /// <summary>PDF 하나를 내용을 되물어도 될 만큼 자세히 정리한 글로. 빈 문자열은 "못 읽는다" — 다시 해봐야 소용없다</summary>
    string ReadPdf(byte[] pdf);

    /// <summary>주고받는 대화 — 성격과 지금까지 오간 말을 통째로. readLinks 면 방금 건넨 링크를 읽어도 된다</summary>
    string Chat(string? persona, IReadOnlyList<LlmMessage> turns, LlmMode mode, bool readLinks = false);

    /// <summary>rule 대로 said 를 보고 번호 몇 자만 고르게 한다 — 생각 없이, 답도 아주 짧게 (ChatTodo)</summary>
    string Pick(string rule, string said);
}

/// <summary>화면에 그대로 보여줄 실패</summary>
public class LlmException : Exception
{
    public LlmException(string message) : base(message) { }
}
