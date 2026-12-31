using Kyubey.Chat;
using Kyubey.Core;
using Kyubey.Llm;
using Kyubey.Sync;
using Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;
using Application = Microsoft.Maui.Controls.Application;

namespace Kyubey.Mobile;

/// <summary>앱 하나에 하나씩인 것들 — 동기화, Gemini, 지금 얘기하는 상대. 연결 전이면 PairPage, 아니면 ChatPage 를 띄운다</summary>
public sealed class App : Application
{
    private const string PartnerKey = "partner";

    private LiveSync? sync;
    private GeminiClient? llm;
    private BasePrompt? basePrompt;
    private NavigationPage? pages;

    public LiveSync Sync => sync!;
    public PhoneChat Talk { get; private set; } = null!;

    /// <summary>말풍선 · 화면에 쓰는 색 (유우카 색)</summary>
    public static readonly Color Accent = Color.FromArgb("#5b6fc4");

    protected override Window CreateWindow(IActivationState? activationState)
    {
        if (sync == null)
        {
            // 안 정하면 MAUI 가 화면을 통째로 밀어 올려 제목 줄이 사라진다
            On<Microsoft.Maui.Controls.PlatformConfiguration.Android>().UseWindowSoftInputModeAdjust(WindowSoftInputModeAdjust.Resize);
            llm = new GeminiClient();
            basePrompt = new BasePrompt(BasePrompt.DefaultPath);
            Talk = new PhoneChat(llm, ChatProfile.Of(Preferences.Get(PartnerKey, "")) ?? ChatProfile.Default, basePrompt);
            sync = new LiveSync(Paths.JsonDir, LiveSync.DefaultDir) { OnChanged = Take };
            sync.Resume();
        }
        pages = new NavigationPage(Home()) { BarBackgroundColor = Accent, BarTextColor = Colors.White };
        var window = new Window(pages);
        window.Resumed += (_, _) =>
        {
            sync.Wake();
            Talk.Retry();
        };
        window.Stopped += (_, _) => sync.Flush();
        Talk.Retry();
        return window;
    }

    private Page Home() => Sync.Linked ? new ChatPage(this) : new PairPage(this);

    /// <summary>연결했거나 끊었다 — 맞는 화면으로</summary>
    private async Task Restart()
    {
        pages!.Navigation.InsertPageBefore(Home(), pages.RootPage);
        await pages.PopToRootAsync(false);
    }

    /// <summary>QR 로 받은 묶음에 들어간다</summary>
    public async Task Pair(string link)
    {
        var (server, env) = await SyncServer.Accept(link);
        Env.Rewrite(env.ContainsKey, env);
        llm!.Reload();
        Sync.Join(server);
        await Restart();
    }

    /// <summary>연결을 끊고 이 폰의 기록과 키를 지운다. 폰이 남의 손에 가도 안 남게, 또 다음 연결 때 옛 기록이 섞이지 않게</summary>
    public async Task Unpair()
    {
        await Sync.Unlink(false);
        LateWriter.SettleAll();
        foreach (var name in new[] { "partners", "todo" })
            if (Directory.Exists(Paths.Json(name)))
                Directory.Delete(Paths.Json(name), true);
        File.Delete(BasePrompt.DefaultPath);
        File.Delete(Path.Combine(Paths.Home, ".env"));
        Env.Reload();
        llm!.Reload();
        basePrompt!.Reload();
        Pick(ChatProfile.Default);
        await Restart();
    }

    public void Pick(ChatProfile who)
    {
        Preferences.Set(PartnerKey, who.Id);
        Talk.Close();
        Talk = new PhoneChat(llm!, who, basePrompt!);
        Talk.Retry();
    }

    /// <summary>다른 기기에서 바뀐 기록을 다시 읽는다</summary>
    private void Take(IReadOnlyList<string> files)
    {
        if (files.Contains("prompt-base.json"))
            basePrompt!.Reload();
        if (files.Any(f => f.StartsWith("partners/" + Talk.Profile.Id + "/", StringComparison.Ordinal)))
            Talk.Reread();
    }
}
