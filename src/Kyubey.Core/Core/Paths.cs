using System.IO;

namespace Kyubey.Core;

/// <summary>
/// 파일 자리 세 군데.
///
/// - Assets: exe 옆 Assets\ — 글꼴 · 스타일 · 이모지 · 웹 쪽 · 그림. 빌드가 src\Kyubey\Assets 를 옮겨 둔다
/// - Home: .env · 로그 · hotkey.txt 같은 이 PC 의 것. 저장소에서 돌면 저장소 뿌리, 아니면 %APPDATA%\{앱 이름}
/// - JsonDir: 쓰면서 쌓이는 기록 (대화 · 설정 · 할 일 …). 저장소에서 돌면 data\, 아니면 Home\json
///
/// {앱 이름}_DATA 환경 변수(예: KYUBEY_DATA)를 주면 그 폴더를 Home 으로, 그 밑 json\ 을 기록 자리로 쓴다 (시험용).
/// </summary>
public static class Paths
{
    /// <summary>저장소 뿌리를 알아보는 표 — 이 프로젝트 파일이 있는 곳</summary>
    private const string ProjectMarker = @"src\Kyubey\Kyubey.csproj";

    /// <summary>Java 판이 기록을 두던 자리 (저장소 뿌리 기준). 처음 켤 때 data\ 로 옮긴다</summary>
    private const string LegacyJson = @"src\main\resources\json";

    /// <summary>파일에 적힌 Java 판 상대경로의 머리 ("src/main/resources/json/partners/…")</summary>
    private const string LegacyPrefix = "src/main/resources/json/";

    /// <summary>앱과 함께 나가서, 기록 자리에 없으면 처음 켤 때 깔아 주는 기본 파일 (Assets\seed)</summary>
    private static readonly string[] Seeds = ["sites.json", "editors.json"];

    private static readonly Lazy<(string Home, string Json)> places = new(Locate);

    /// <summary>exe 옆 Assets 폴더</summary>
    public static string Assets => Path.Combine(AppContext.BaseDirectory, "Assets");

    /// <summary>.env · 로그 같은 이 PC 의 파일 자리</summary>
    public static string Home => places.Value.Home;

    /// <summary>기록 폴더</summary>
    public static string JsonDir => places.Value.Json;

    /// <summary>기록 폴더 안의 파일 하나</summary>
    public static string Json(string name) => Path.Combine(JsonDir, name);

    /// <summary>저장소에서 돌고 있으면 그 뿌리, 아니면 null</summary>
    public static string? RepoRoot { get; } = FindRepo();

    /// <summary>
    /// 파일에 적힌 경로를 실제 자리로. 사진 · 프사는 기록 폴더 기준 상대경로("partners/pink/…")로 적는다.
    /// Java 판이 적은 "src/main/resources/json/…" 도 알아듣는다. 절대경로면 그대로
    /// </summary>
    public static string Resolve(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";
        if (Path.IsPathRooted(path))
            return path;
        var rel = path.Replace('\\', '/');
        if (rel.StartsWith(LegacyPrefix, StringComparison.OrdinalIgnoreCase))
            rel = rel[LegacyPrefix.Length..];
        return Path.GetFullPath(Path.Combine(JsonDir, rel));
    }

    /// <summary>기록 폴더 밑 파일이면 그 기준 상대경로 (/ 로 이은 것) 로, 아니면 그대로</summary>
    public static string Relative(string full)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(JsonDir)) + Path.DirectorySeparatorChar;
        var abs = Path.GetFullPath(full);
        return abs.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? abs[root.Length..].Replace('\\', '/') : abs;
    }

    private static (string, string) Locate()
    {
        string home, json;
        var fromEnv = Environment.GetEnvironmentVariable(AppInfo.Name.ToUpperInvariant() + "_DATA");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            home = Path.GetFullPath(fromEnv);
            json = Path.Combine(home, "json");
        }
        else if (AppInfo.DataInRepo && RepoRoot != null)
        {
            home = RepoRoot;
            json = Path.Combine(home, "data");
            MoveLegacy(Path.Combine(home, LegacyJson), json);
        }
        else
        {
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.Name);
            json = Path.Combine(home, "json");
        }
        Directory.CreateDirectory(json);
        Seed(json);
        return (home, json);
    }

    private static string? FindRepo()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, ProjectMarker)))
                    return dir.FullName;
            }
        }
        return null;
    }

    /// <summary>
    /// Java 판 자리(src\main\resources\json)에 남은 기록을 data\ 로 통째로 옮긴다. data\ 가 벌써 있으면 안 건드린다 —
    /// 옛 것으로 새 걸 덮지 않게. 옮긴 뒤 비어 버린 src\main\resources · src\main 도 치운다
    /// </summary>
    private static void MoveLegacy(string legacy, string json)
    {
        if (Directory.Exists(json) || !Directory.Exists(legacy))
            return;
        try
        {
            Directory.Move(legacy, json);
            for (var dir = Directory.GetParent(legacy); dir != null && dir.Name != "src"; dir = dir.Parent)
            {
                if (dir.EnumerateFileSystemInfos().Any())
                    break;
                dir.Delete();
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[paths] 예전 기록을 못 옮겼어: " + e.Message);
        }
    }

    private static void Seed(string json)
    {
        foreach (var name in Seeds)
        {
            var target = Path.Combine(json, name);
            var source = Path.Combine(Assets, "seed", name);
            try
            {
                if (!File.Exists(target) && File.Exists(source))
                    File.Copy(source, target);
            }
            catch (IOException e)
            {
                System.Diagnostics.Debug.WriteLine("[paths] 기본 파일을 못 깔았어: " + e.Message);
            }
        }
    }
}
