using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Kyubey.Core;

namespace Kyubey.Index;

/// <summary>
/// 설치된 프로그램을 훑어서 installed.json 으로 뽑는다 (Java 판 AppMapper 그대로).
/// - 바로가기(.lnk): 시작 메뉴 / 바탕화면 → 값은 .lnk 전체 경로
/// - 스토어 앱(UWP): .lnk 가 없는 애들 → 값은 "shell:AppsFolder\&lt;AppUserModelID&gt;"
/// </summary>
public static partial class AppMapper
{
    public const string UwpPrefix = @"shell:AppsFolder\";

    [GeneratedRegex(@"(?i).*(uninstall|설치 제거|프로그램 삭제|release notes|readme|documentation|dokumentation|user manual|매뉴얼|사용 설명서|license|라이선스|homepage|\bfaq\b).*")]
    private static partial Regex Noise();

    /// <summary>시작 프로그램 폴더는 자동실행 설정이라 건너뜀</summary>
    private static readonly HashSet<string> skipDirs = new(StringComparer.OrdinalIgnoreCase) { "startup", "시작프로그램" };

    public static void Run()
    {
        var installed = Scan();
        var sorted = new SortedDictionary<string, string>(installed, StringComparer.Ordinal);
        JsonFiles.Write(Paths.Json("installed.json"), sorted);
        Debug.WriteLine($"설치된 앱 {installed.Count}개 저장 완료");
    }

    /// <summary>앱 이름 → 실행 대상</summary>
    public static Dictionary<string, string> Scan()
    {
        var result = new Dictionary<string, string>();
        CollectShortcuts(result);
        CollectStoreApps(result);
        return result;
    }

    private static IEnumerable<string> ShortcutRoots()
    {
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        var user = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        return new[] { common, user, desktop, publicDesktop }.Where(p => !string.IsNullOrEmpty(p));
    }

    private static void CollectShortcuts(Dictionary<string, string> result)
    {
        foreach (var root in ShortcutRoots())
        {
            if (!Directory.Exists(root))
                continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var file in Directory.EnumerateFiles(root, "*.lnk", options))
            {
                if (UnderSkippedDir(root, file))
                    continue;
                var name = Path.GetFileNameWithoutExtension(file);
                if (Noise().IsMatch(name))
                    continue;
                // 같은 이름이 여러 군데 있으면 먼저 찾은 쪽
                result.TryAdd(name, Path.GetFullPath(file));
            }
        }
    }

    private static bool UnderSkippedDir(string root, string file)
    {
        var relative = Path.GetRelativePath(root, Path.GetDirectoryName(file)!);
        return relative.Split(Path.DirectorySeparatorChar).Any(skipDirs.Contains);
    }

    /// <summary>.lnk 가 없는 스토어 앱은 Get-StartApps 로만 잡힌다</summary>
    private static void CollectStoreApps(Dictionary<string, string> result)
    {
        const string script = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; "
            + "Get-StartApps | Where-Object { $_.AppID -like '*!*' } | "
            + "ForEach-Object { $_.Name + \"`t\" + $_.AppID }";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        try
        {
            var info = new ProcessStartInfo("powershell")
            {
                ArgumentList = { "-NoProfile", "-NonInteractive", "-EncodedCommand", encoded },
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(info);
            if (process == null)
                return;
            string? line;
            while ((line = process.StandardOutput.ReadLine()) != null)
            {
                var tab = line.IndexOf('\t');
                if (tab <= 0)
                    continue;
                var name = line[..tab].Trim();
                var appId = line[(tab + 1)..].Trim();
                if (name.Length == 0 || appId.Length == 0 || Noise().IsMatch(name))
                    continue;
                result.TryAdd(name, UwpPrefix + appId);
            }
            process.WaitForExit();
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[scan] 스토어 앱을 못 훑었어: {e.Message}");
        }
    }
}
