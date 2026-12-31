namespace Kyubey;

/// <summary>
/// 앱 이름처럼 판마다 다른 값을 한데 모았다. makeit 브랜치는 이 파일을 Makeit 값으로 바꿔 둔다 —
/// 딴 파일에 이름을 박지 말고 여기서 꺼내 써야 main 을 merge 할 때 충돌이 적다.
/// </summary>
public static class AppInfo
{
    /// <summary>앱 이름. %APPDATA% 아래 데이터 폴더 이름, 데이터 폴더를 바꾸는 환경 변수({Name}_DATA)에도 쓴다</summary>
    public const string Name = "Kyubey";

    /// <summary>위젯 창 제목. 작업 표시줄에 뜨고, Foreground 가 창을 찾을 때도 쓴다</summary>
    public const string WindowTitle = "Kyubey";

    /// <summary>윈도우 알림 머리에 뜨는 이름</summary>
    public const string NotifyName = "Kyubey Chat";

    /// <summary>알림 발신자 ID. 알림 센터 설정이 이걸로 묶이니 한 번 정하면 안 바꾼다</summary>
    public const string NotifyAppId = "Kyubey.Madoka";

    /// <summary>하나만 뜨게 잡는 뮤텍스 · 이미 뜬 쪽을 깨우는 신호 이름. 다른 판과 겹치면 안 된다</summary>
    public const string InstanceId = "Kyubey.CSharp";

    /// <summary>웹에 밝히는 클라이언트 이름 (위키미디어가 요구한다)</summary>
    public const string UserAgent = "Kyubey/1.0 (desktop chat widget)";

    /// <summary>
    /// 저장소에서 돌릴 때 기록을 저장소 안 data\ 에 둘지. 아니면 늘 %APPDATA%\{Name} 에 둔다.
    /// Kyubey 는 저장소째 받아 run.bat 으로 쓰고, Makeit 은 설치해서 쓴다
    /// </summary>
    public const bool DataInRepo = true;

    /// <summary>GitHub Release 로 업데이트를 찾는지 (설치판만). Kyubey 는 저장소를 pull 해서 받는다</summary>
    public const bool Updates = false;

    /// <summary>업데이트를 찾는 GitHub 저장소</summary>
    public const string Repository = "Soapiest0821/Kyubey";

    /// <summary>폰과 기록을 맞추는 서버 (server/). 비었으면 아직 없는 것. .env 의 SYNC_SERVER 가 있으면 그걸 쓴다</summary>
    public const string SyncServer = "";

    /// <summary>이 판의 Release 태그 머리 (태그는 이 뒤에 1.2.3). 설치 파일은 {Name}-1.2.3.msi</summary>
    public const string ReleaseTagPrefix = "kyubey-v";
}
