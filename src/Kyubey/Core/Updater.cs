using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using Kyubey.Ui;

namespace Kyubey.Core;

/// <summary>
/// 켤 때 GitHub Release 에서 새 버전을 찾아, 사용자가 받으면 MSI 로 업그레이드한다 (AppInfo.Updates 인 판만).
///
/// Release 는 {ReleaseTagPrefix}1.2.3 태그에 {Name}-1.2.3.msi 와 .msi.sha256 을 함께 올린 것만 본다.
/// 같은 저장소에 딴 판 Release 가 있어도 태그 머리가 달라 섞이지 않는다.
///
/// 실행 중에는 설치 파일을 바꿀 수 없어서, 이 프로세스가 끝나길 기다렸다가 설치하고 다시 켜는 일을
/// PowerShell 에 맡기고 끈다. 저장소에서 돌 때(개발 실행)는 아무것도 하지 않는다.
/// </summary>
public static class Updater
{
    private static string Releases => $"https://api.github.com/repos/{AppInfo.Repository}/releases?per_page=30";
    private static string Downloads => $"https://github.com/{AppInfo.Repository}/releases/download/";

    private static readonly HttpClient Http = CreateClient();

    private sealed record Release(string Version, string Msi, string Sha256);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name + "-updater");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>설치해서 쓰는 판인지 — 업데이트를 받는 판이고 저장소 밖에서 돌고 있으면</summary>
    public static bool Packaged => AppInfo.Updates && Paths.RepoRoot == null;

    /// <summary>지금 앱 버전 ("1.2.3"). csproj 의 Version 이 들어온다</summary>
    public static string CurrentVersion
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version;
            return v == null ? "" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    /// <summary>뒤에서 새 버전을 찾아 보고, 있으면 물어본다. 실패해도 앱 사용에는 지장이 없게 넘어간다</summary>
    public static void Check(Window owner)
    {
        if (!Packaged)
            return;
        var current = CurrentVersion;
        _ = Task.Run(async () =>
        {
            try
            {
                var release = await FetchLatest(current);
                if (release != null)
                    await owner.Dispatcher.InvokeAsync(() => Offer(owner, current, release));
            }
            catch (Exception e)
            {
                Debug.WriteLine("[update] 새 버전 확인 실패: " + e.Message);
            }
        });
    }

    /// <summary>/update — 지금 버전을 알리고 새 버전을 바로 찾는다. 찾지 못한 이유도 화면에 보여준다</summary>
    public static void CheckNow(Window owner)
    {
        var current = CurrentVersion;
        if (!Packaged)
        {
            Notice.Info(owner, "지금 버전은 " + current + " 이야.\n업데이트는 설치한 앱에서만 돼.");
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var release = await FetchLatest(current);
                await owner.Dispatcher.InvokeAsync(() =>
                {
                    if (release == null)
                        Notice.Info(Shown(owner), "지금 " + current + " 이 최신 버전이야.");
                    else
                        Offer(owner, current, release);
                });
            }
            catch (Exception e)
            {
                await owner.Dispatcher.InvokeAsync(() => Notice.Warn(Shown(owner),
                    "새 버전을 확인하지 못했어. 지금 버전은 " + current + " 이야.\n" + e.Message));
            }
        });
    }

    /// <summary>숨겨진 창에 알림을 붙이면 안 보일 수 있어서, 떠 있는 창일 때만 주인으로 쓴다</summary>
    private static Window? Shown(Window owner) => owner.IsVisible ? owner : null;

    private static async Task<Release?> FetchLatest(string current) =>
        Latest(await FetchText(Releases), current);

    private static void Offer(Window owner, string current, Release release)
    {
        var message = "새 버전이 나왔어.\n" + current + " → " + release.Version;
        if (Notice.Ask(Shown(owner), message, "업데이트", "나중에") != 0)
            return;
        _ = Task.Run(async () =>
        {
            try
            {
                var msi = await Download(release);
                await owner.Dispatcher.InvokeAsync(() => Install(owner, release, msi));
            }
            catch (Exception e)
            {
                await owner.Dispatcher.InvokeAsync(() => Notice.Warn(Shown(owner), "업데이트를 받지 못했어.\n" + e.Message));
            }
        });
    }

    private static void Install(Window owner, Release release, string msi)
    {
        if (Notice.Ask(Shown(owner), release.Version + " 을 받았어.\n지금 앱을 껐다 켜면서 설치할까?", "설치", "나중에") != 0)
            return;
        try
        {
            var exe = Environment.ProcessPath ?? throw new IOException("내 exe 자리를 못 찾았어");
            var log = Path.Combine(Path.GetDirectoryName(msi)!, "install.log");
            var args = $"/i \"{msi}\" /passive /norestart /l*v \"{log}\"";
            AfterExit(exe, CloseOthers(exe) + InstallScript(args, release.Version));
            Application.Current.Shutdown();
        }
        catch (Exception e)
        {
            Notice.Warn(Shown(owner), "설치를 시작하지 못했어.\n" + e.Message);
        }
    }

    /// <summary>
    /// 설치 전에 같은 실행 파일로 뜬 앱을 모두 끈다. 숨겨 둔 앱이 하나라도 남으면 파일을 쥐고 있어서
    /// MSI 가 오류 1304 로 실패하고, 기존 설치까지 망가진다.
    /// </summary>
    private static string CloseOthers(string exe)
    {
        var running = $"Get-Process -Name {Quote(Path.GetFileNameWithoutExtension(exe))} -ErrorAction SilentlyContinue"
            + $" | Where-Object {{ $_.Path -eq {Quote(exe)} }}";
        return running + " | Stop-Process -Force -ErrorAction SilentlyContinue\n"
            + "$deadline = (Get-Date).AddSeconds(15)\n"
            + $"while (({running}) -and (Get-Date) -lt $deadline) {{ Start-Sleep -Milliseconds 200 }}\n";
    }

    /// <summary>설치가 실패하면 앱이 사라져 있을 수 있으니, 아무 말 없이 끝내지 않고 알린다</summary>
    private static string InstallScript(string args, string version)
    {
        var message = AppInfo.Name + " " + version + " 설치에 실패했어.\n"
            + "GitHub Release 에서 MSI 를 받아 직접 설치해 줘. 대화와 설정은 그대로 남아 있어.";
        return $"$install = Start-Process msiexec.exe -Wait -PassThru -ArgumentList {Quote(args)}\n"
            + "if ($install.ExitCode -notin 0, 3010) {\n"
            + "  Add-Type -AssemblyName PresentationFramework\n"
            + $"  [void][System.Windows.MessageBox]::Show({Quote(message)}, {Quote(AppInfo.Name)})\n"
            + "}\n";
    }

    /// <summary>이 프로세스가 끝나길 기다렸다가 script 를 돌리고, 앱을 다시 켜는 PowerShell 을 띄운다</summary>
    private static void AfterExit(string exe, string script)
    {
        var body = $"Wait-Process -Id {Environment.ProcessId} -Timeout 60 -ErrorAction SilentlyContinue\n"
            + script
            + $"Start-Process {Quote(exe)}\n";
        // 경로에 한글이나 따옴표가 있어도 깨지지 않게 PowerShell 이 받는 UTF-16 인코딩으로 넘긴다
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(body));
        Process.Start(new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-EncodedCommand", encoded },
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }

    /// <summary>PowerShell 작은따옴표 문자열</summary>
    private static string Quote(string text) => "'" + text.Replace("'", "''") + "'";

    private static readonly Regex VersionShape = new(@"^\d+\.\d+\.\d+$");

    /// <summary>지금보다 새 버전 중 가장 높은 것. 없으면 null. 설치 파일이 갖춰진 정식 Release 만 친다</summary>
    private static Release? Latest(string json, string current)
    {
        Release? best = null;
        using var doc = JsonDocument.Parse(json);
        foreach (var node in doc.RootElement.EnumerateArray())
        {
            if (Bool(node, "draft") || Bool(node, "prerelease"))
                continue;
            var tag = node.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            if (!tag.StartsWith(AppInfo.ReleaseTagPrefix, StringComparison.Ordinal))
                continue;
            var version = tag[AppInfo.ReleaseTagPrefix.Length..];
            if (!VersionShape.IsMatch(version) || Compare(version, current) <= 0)
                continue;
            if (best != null && Compare(version, best.Version) <= 0)
                continue;
            var msi = Asset(node, $"{AppInfo.Name}-{version}.msi");
            var sha = Asset(node, $"{AppInfo.Name}-{version}.msi.sha256");
            if (msi != null && sha != null)
                best = new Release(version, msi, sha);
        }
        return best;
    }

    private static bool Bool(JsonElement node, string name) =>
        node.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? Asset(JsonElement release, string name)
    {
        if (!release.TryGetProperty("assets", out var assets))
            return null;
        foreach (var asset in assets.EnumerateArray())
        {
            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
            var assetName = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (assetName == name && url.StartsWith(Downloads, StringComparison.Ordinal))
                return url;
        }
        return null;
    }

    /// <summary>1.2.10 이 1.2.9 보다 크게, 점으로 나눈 숫자끼리 견준다</summary>
    private static int Compare(string a, string b)
    {
        if (!VersionShape.IsMatch(b))
            return 1;
        var left = a.Split('.').Select(int.Parse).ToArray();
        var right = b.Split('.').Select(int.Parse).ToArray();
        for (var i = 0; i < 3; i++)
        {
            var order = left[i].CompareTo(right[i]);
            if (order != 0)
                return order;
        }
        return 0;
    }

    /// <summary>sha256sum 꼴("해시  파일이름")이든 해시만 있든 해시를 꺼낸다</summary>
    private static string ParseHash(string text)
    {
        var hash = text.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() ?? "";
        if (!Regex.IsMatch(hash, "^[0-9a-f]{64}$"))
            throw new IOException("sha256 파일이 이상해");
        return hash;
    }

    /// <summary>설치 파일을 받아 해시를 맞춰 본다. 같은 파일을 이미 받아 뒀으면 그대로 쓴다</summary>
    private static async Task<string> Download(Release release)
    {
        var expected = ParseHash(await FetchText(release.Sha256));
        var dir = Path.Combine(Paths.Home, "update");
        Directory.CreateDirectory(dir);
        var msi = Path.Combine(dir, $"{AppInfo.Name}-{release.Version}.msi");
        if (File.Exists(msi) && expected == Sha256(msi))
            return msi;

        var part = msi + ".part";
        using (var response = await Http.GetAsync(release.Msi, HttpCompletionOption.ResponseHeadersRead))
        {
            if (!response.IsSuccessStatusCode)
                throw new IOException($"다운로드 실패 (HTTP {(int)response.StatusCode})");
            await using var file = File.Create(part);
            await response.Content.CopyToAsync(file);
        }
        if (expected != Sha256(part))
        {
            File.Delete(part);
            throw new IOException("받은 파일의 해시가 맞지 않아");
        }
        File.Move(part, msi, overwrite: true);
        return msi;
    }

    private static string Sha256(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static async Task<string> FetchText(string url)
    {
        using var response = await Http.GetAsync(url);
        var status = (int)response.StatusCode;
        if (status is 403 or 429)
            throw new IOException("GitHub 호출 제한에 걸렸어. 조금 뒤에 다시 해줘.");
        if (status != 200)
            throw new IOException("서버가 " + status + " 으로 답했어.");
        return await response.Content.ReadAsStringAsync();
    }
}
