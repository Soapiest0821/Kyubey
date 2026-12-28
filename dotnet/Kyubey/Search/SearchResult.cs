namespace Kyubey.Search;

public enum ResultType
{
    Folder, App, EditorFolder, Google, SiteSearch, SiteHome, Cmd, Builtin, History
}

/// <param name="Display">목록에 뜨는 글자</param>
/// <param name="Primary">폴더 경로 / 앱 경로 / 에디터 명령 / 실행할 명령 / 내장 명령 이름 / 지난 명령 한 줄</param>
/// <param name="Secondary">에디터·명령일 땐 폴더 경로, 내장 명령일 땐 인자</param>
/// <param name="Completion">Tab 을 눌렀을 때 입력창에 채울 글자. 없으면 null</param>
public sealed record SearchResult(
    string Display,
    ResultType Type,
    string Primary,
    string? Secondary = null,
    string? Completion = null)
{
    public override string ToString() => Display;
}
