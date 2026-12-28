using System.IO;

namespace Kyubey.Core;

/// <summary>
/// Java 판과 같은 데이터 파일을 읽고 쓰려고, Java 프로젝트 뿌리(src\main\resources\json 이 있는 곳)를 찾는다.
///
/// Java 판은 실행 위치 기준 상대경로("src/main/resources/json/...")로 파일을 연다.
/// C# 판은 dotnet\Kyubey\bin\... 에서 뜨니까, 실행 위치와 exe 위치에서 위로 올라가며 그 폴더를 찾는다.
/// KYUBEY_HOME 환경 변수를 주면 그걸 먼저 쓴다.
/// </summary>
public static class Paths
{
    private const string JsonRelative = @"src\main\resources\json";

    private static readonly Lazy<string> root = new(FindRoot);

    /// <summary>Java 프로젝트 뿌리 (run.bat · .env · src 가 있는 곳)</summary>
    public static string Root => root.Value;

    /// <summary>src\main\resources</summary>
    public static string Resources => Path.Combine(Root, "src", "main", "resources");

    /// <summary>src\main\resources\json</summary>
    public static string JsonDir => Path.Combine(Root, JsonRelative);

    /// <summary>json 폴더 안의 파일 하나</summary>
    public static string Json(string name) => Path.Combine(JsonDir, name);

    /// <summary>
    /// 파일에 적힌 경로를 실제 자리로 — Java 판은 사진 · 프사를 "src/main/resources/json/…" 처럼
    /// 프로젝트 뿌리 기준 상대경로로 적는다. 절대경로면 그대로
    /// </summary>
    public static string Resolve(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";
        return Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(Root, path));
    }

    /// <summary>뿌리 밑 파일이면 Java 판처럼 뿌리 기준 상대경로 (/ 로 이은 것) 로, 아니면 그대로</summary>
    public static string Relative(string full)
    {
        var root = Path.GetFullPath(Root).TrimEnd('\\') + "\\";
        var abs = Path.GetFullPath(full);
        return abs.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? abs[root.Length..].Replace('\\', '/') : abs;
    }

    private static string FindRoot()
    {
        var fromEnv = Environment.GetEnvironmentVariable("KYUBEY_HOME");
        if (!string.IsNullOrWhiteSpace(fromEnv) && Directory.Exists(fromEnv))
            return Path.GetFullPath(fromEnv);

        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, JsonRelative)))
                    return dir.FullName;
            }
        }

        // 못 찾았으면 실행 위치에 새로 깐다 — Java 판도 없는 파일은 알아서 만든다
        return Environment.CurrentDirectory;
    }
}
