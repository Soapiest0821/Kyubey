using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;
using Kyubey.Core;
using Kyubey.Index;

namespace Kyubey.Search;

/// <summary>
/// 등록 json 들을 읽어 들고, 고른 결과를 실제로 연다 (Java 판 MacroManager).
/// 파일 형식은 Java 판과 똑같다 — 두 판이 같은 파일을 번갈아 써도 된다.
/// </summary>
public sealed class Launcher
{
    public sealed class SiteEntry
    {
        [JsonPropertyName("home")] public string? Home { get; set; }
        [JsonPropertyName("search")] public string? Search { get; set; }
    }

    public sealed class AliasEntry
    {
        [JsonPropertyName("target")] public string Target { get; set; } = "";
        [JsonPropertyName("type")] public string Type { get; set; } = "";
    }

    /// <summary>콘솔에서 돌릴 명령 한 줄 + 어느 폴더에서 돌릴지 (dir 은 비워둘 수 있다)</summary>
    public sealed class CmdEntry
    {
        [JsonPropertyName("dir")] public string? Dir { get; set; }
        [JsonPropertyName("cmd")] public string? Cmd { get; set; }
    }

    /// <summary>Resolver 와 같이 보는 맵들. 이름은 전부 대소문자를 안 가린다</summary>
    public sealed class Registry
    {
        public SortedDictionary<string, AliasEntry> Aliases = Empty<AliasEntry>();
        public SortedDictionary<string, List<string>> Dirs = Empty<List<string>>();
        public SortedDictionary<string, string> Apps = Empty<string>();
        public SortedDictionary<string, string> Editors = Empty<string>();
        public SortedDictionary<string, string> Installed = Empty<string>();
        public SortedDictionary<string, SiteEntry> Sites = Empty<SiteEntry>();
        public SortedDictionary<string, CmdEntry> Cmds = Empty<CmdEntry>();
        public SortedDictionary<string, Dictionary<string, int>> Frequency = Empty<Dictionary<string, int>>();

        private static SortedDictionary<string, T> Empty<T>() => new(StringComparer.OrdinalIgnoreCase);
    }

    private static string AliasesPath => Paths.Json("aliases.json");
    private static string TopPath => Paths.Json("top.json");
    private static string AppsPath => Paths.Json("apps.json");
    private static string EditorsPath => Paths.Json("editors.json");
    private static string SitesPath => Paths.Json("sites.json");
    /// <summary>검색 주소 없이 열기만 하는 사이트</summary>
    private static string BookmarksPath => Paths.Json("bookmarks.json");
    private static string CmdsPath => Paths.Json("cmds.json");
    public static string DirsPath => Paths.Json("dirs.json");

    private readonly Registry registry = new();
    private readonly Resolver resolver;

    public Launcher()
    {
        registry.Aliases = JsonFiles.ReadMap<AliasEntry>(AliasesPath);
        registry.Dirs = JsonFiles.ReadMap<List<string>>(DirsPath);
        registry.Apps = JsonFiles.ReadMap<string>(AppsPath);
        registry.Editors = JsonFiles.ReadMap<string>(EditorsPath);
        registry.Sites = LoadSites();
        registry.Cmds = JsonFiles.ReadMap<CmdEntry>(CmdsPath);
        registry.Installed = LoadInstalled();
        LoadFrequency();
        resolver = new Resolver(registry);
    }

    public IDictionary<string, Dictionary<string, int>> Frequency => registry.Frequency;

    public List<SearchResult> Resolve(string input) => resolver.Resolve(input);

    private static SortedDictionary<string, SiteEntry> LoadSites()
    {
        var map = JsonFiles.ReadMap<SiteEntry>(SitesPath);
        foreach (var (key, value) in JsonFiles.ReadMap<SiteEntry>(BookmarksPath))
            map[key] = value;
        return map;
    }

    /// <summary>installed.json 이 아직 없으면 그 자리에서 한 번 훑어 만든다</summary>
    private static SortedDictionary<string, string> LoadInstalled()
    {
        var path = Paths.Json("installed.json");
        if (!File.Exists(path))
            AppMapper.Run();
        return JsonFiles.ReadMap<string>(path);
    }

    /// <summary>"scan" — 앱을 새로 깔았을 때 다시 훑기</summary>
    public int RescanInstalledApps()
    {
        AppMapper.Run();
        JsonFiles.Replace(registry.Installed, JsonFiles.ReadMap<string>(Paths.Json("installed.json")));
        return registry.Installed.Count;
    }

    /// <summary>폴더를 새로 훑은 뒤 dirs.json 을 다시 읽는다</summary>
    public int ReloadDirs()
    {
        JsonFiles.Replace(registry.Dirs, JsonFiles.ReadMap<List<string>>(DirsPath));
        return registry.Dirs.Count;
    }

    /// <summary>등록 json 들을 다시 읽는다 (등록 창에서 저장한 뒤 · Java 판에서 고친 뒤)</summary>
    public void ReloadRegistry()
    {
        JsonFiles.Replace(registry.Apps, JsonFiles.ReadMap<string>(AppsPath));
        JsonFiles.Replace(registry.Aliases, JsonFiles.ReadMap<AliasEntry>(AliasesPath));
        JsonFiles.Replace(registry.Sites, LoadSites());
        JsonFiles.Replace(registry.Cmds, JsonFiles.ReadMap<CmdEntry>(CmdsPath));
        JsonFiles.Replace(registry.Editors, JsonFiles.ReadMap<string>(EditorsPath));
    }

    // ── 많이 고른 것 (top.json) ──

    /// <summary>키워드별 횟수도 대소문자를 안 가린다 — 예전에 "Dev" / "dev" 로 따로 쌓인 건 합친다</summary>
    private void LoadFrequency()
    {
        var raw = JsonFiles.Read<Dictionary<string, Dictionary<string, int>>>(TopPath);
        if (raw == null)
        {
            if (!File.Exists(TopPath))
                SaveFrequency();
            return;
        }
        foreach (var (key, counts) in raw)
        {
            if (!registry.Frequency.TryGetValue(key, out var merged))
                registry.Frequency[key] = merged = new Dictionary<string, int>();
            foreach (var (path, n) in counts)
                merged[path] = merged.GetValueOrDefault(path) + n;
        }
    }

    private void SaveFrequency() => JsonFiles.Write(TopPath, registry.Frequency);

    public void IncrementFrequency(string key, string path)
    {
        key = key.Trim();
        if (!registry.Frequency.TryGetValue(key, out var counts))
            registry.Frequency[key] = counts = new Dictionary<string, int>();
        counts[path] = counts.GetValueOrDefault(path) + 1;
        SaveFrequency();
    }

    // ── 열기 ──

    public void Execute(SearchResult result)
    {
        try
        {
            switch (result.Type)
            {
                case ResultType.Folder:
                    Process.Start("explorer.exe", Quote(result.Primary));
                    break;
                case ResultType.App:
                case ResultType.SiteSearch:
                case ResultType.SiteHome:
                    Open(result.Primary);
                    break;
                case ResultType.EditorFolder:
                    Process.Start(new ProcessStartInfo(result.Primary) { ArgumentList = { result.Secondary ?? "" }, UseShellExecute = false });
                    break;
                case ResultType.Google:
                    Open("https://www.google.com/search?q=" + WebUtility.UrlEncode(result.Primary));
                    break;
                case ResultType.Cmd:
                    RunShellCommand(result.Primary, result.Secondary);
                    break;
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[launch] {result.Primary} 를 못 열었어: {e.Message}");
        }
    }

    /// <summary>앱(.lnk · .exe) · 주소 · 폴더 · 스토어 앱을 연다</summary>
    private static void Open(string target)
    {
        // 스토어 앱은 explorer 로 넘겨야 열린다. 폴더를 등록해둔 거면 탐색기로
        if (target.StartsWith(AppMapper.UwpPrefix, StringComparison.OrdinalIgnoreCase) || Directory.Exists(target))
        {
            Process.Start("explorer.exe", Quote(target));
            return;
        }
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    /// <summary>
    /// 등록해둔 명령을 새 콘솔 창에서 돌린다. 따옴표가 깨지지 않게 임시 .bat 에 그대로 적어서 띄운다.
    /// 콘솔은 시스템 코드 페이지(한국어 윈도우면 949)로 읽으니 .bat 도 그걸로 적는다.
    /// </summary>
    private static void RunShellCommand(string command, string? dir)
    {
        var bat = Path.Combine(Path.GetTempPath(), "widget-cmd-" + Guid.NewGuid().ToString("N")[..8] + ".bat");
        var script = new StringBuilder("@echo off\r\n");
        if (!string.IsNullOrWhiteSpace(dir))
            script.Append("cd /d \"").Append(dir).Append("\"\r\n");
        script.Append(command).Append("\r\n");
        script.Append("echo.\r\npause\r\n");
        // 다 돌고 나면 스스로 지운다
        script.Append("(goto) 2>nul & del \"%~f0\"\r\n");

        File.WriteAllText(bat, script.ToString(), NativeEncoding());
        Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "start", "", bat }, UseShellExecute = false, CreateNoWindow = true });
    }

    private static Encoding NativeEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
        }
        catch (Exception)
        {
            return Encoding.Default;
        }
    }

    /// <summary>Java 판 Runtime.exec 처럼 띄어쓰기가 있을 때만 감싼다 — explorer 는 따옴표 붙은 shell: 주소를 못 알아듣는다</summary>
    private static string Quote(string path) => path.Contains(' ') ? "\"" + path + "\"" : path;
}
