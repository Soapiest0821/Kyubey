using System.Windows;
using System.Windows.Threading;
using Kyubey.Chat;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Llm;
using Kyubey.Share;
using Kyubey.Ui;

namespace Kyubey.Sync;

/// <summary>"폰 연결" 창 — 처음이면 묶음을 만들고, 폰이 찍을 QR 을 띄운다. 복구 코드와 연결 끊기도 여기 있다</summary>
public sealed class PhoneDialog
{
    /// <summary>서버가 QR 을 맡아 주는 시간</summary>
    private static readonly TimeSpan QrLife = TimeSpan.FromMinutes(5);
    private const double TextWidth = 300;

    private readonly LiveSync sync;
    private readonly FxStage dialog = new();
    private readonly FxVBox page = new(12) { Alignment = Pos.Center };
    private readonly FxLabel state = Note("");
    private readonly DispatcherTimer qrClock = new() { Interval = QrLife };
    private bool busy;

    private PhoneDialog(LiveSync sync) => this.sync = sync;

    public static void Show(Window? owner, LiveSync sync)
    {
        if (!sync.Linked && LiveSync.Address == null)
        {
            Notice.Info(owner, "폰이랑 기록을 맞춰 줄 서버가 아직 없어.\n\n.env 에 SYNC_SERVER=주소 를 적으면 연결할 수 있어. (서버 띄우는 법은 server/README.md)");
            return;
        }
        new PhoneDialog(sync).Open(owner);
    }

    private void Open(Window? owner)
    {
        dialog.Root = Build();
        void Update() => state.Text = sync.State;
        sync.StateChanged += Update;
        dialog.Closed += (_, _) =>
        {
            sync.StateChanged -= Update;
            qrClock.Stop();
        };
        qrClock.Tick += (_, _) => Home();
        Home();
        dialog.ShowAndWait(owner);
    }

    /// <summary>창 틀. 화면마다 page 안만 갈아 끼운다</summary>
    private FrameworkElement Build()
    {
        Css.Add(page, "dialog-root", "notice-root");
        page.Padding = new Thickness(22);
        page.MaxWidth = 380;
        return page;
    }

    /// <summary>창 없이 화면 하나만 (SelfTest.Render)</summary>
    internal static FrameworkElement Preview(LiveSync sync, bool qr)
    {
        var made = new PhoneDialog(sync);
        if (qr)
            made.ShowQr("kyubey://pair?s=https%3A%2F%2Fkyubey-sync.example.workers.dev&k=ABCD-EFGH-JKLM-NPQR-STUV-WXYZ-2345-6789");
        else
            made.Home();
        return made.Build();
    }

    private void Fill(params UIElement[] parts)
    {
        qrClock.Stop();
        page.Children.Clear();
        page.Add(new FxLabel("📱 폰 연결", "notice-title"));
        page.Add(parts);
    }

    private void Home()
    {
        state.Text = sync.State;
        if (sync.Linked)
        {
            Fill(state, Note("대화 · 호감도 · 기억 · 할 일을 폰과 맞추고 있어."),
                Row(Button("QR 띄우기", () => Try(ShowQr), true), Button("복구 코드", ShowCode)),
                Row(Button("연결 끊기", Unlink), Close()));
            return;
        }
        Fill(Note("대화 · 호감도 · 기억 · 할 일을 폰이랑 맞춰. PC 가 꺼져 있어도 폰에서 이어서 얘기할 수 있어."),
            Note("기록은 이 PC 에서 잠가서 보내. 서버는 내용을 못 읽고, 푸는 열쇠는 내 기기에만 있어.\n연결하기 전에 지금 기록의 사본을 떠 둘게."),
            Row(Button("연결 시작", () => Try(async () =>
            {
                await sync.Start(LiveSync.Address!);
                await ShowQr();
            }), true), Button("복구 코드로", AskCode), Close()));
    }

    private async Task ShowQr()
    {
        var env = GeminiClient.EnvToShare();
        env[PhoneChat.ThinkingName] = Settings.Load().ChatThinking;
        var link = await sync.Server!.Offer(env);
        ShowQr(link);
    }

    private void ShowQr(string link)
    {
        Fill(ShareDialog.Qr(link), Note("폰 앱에서 이 QR 을 찍어 줘. 5분 안에 한 번만 쓸 수 있어."),
            Note("⚠ 찍은 기기는 대화를 다 보고 Gemini 키도 같이 받으니, 남한테 보여 주면 안 돼."),
            Row(Button("새 QR", () => Try(ShowQr)), Button("뒤로", Home), Close()));
        qrClock.Start();
    }

    private void ShowCode()
    {
        var code = new FxTextField(sync.Server!.Key.Code) { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxWidth = TextWidth };
        Fill(code, Note("기기를 다 잃어버려도 이 코드가 있으면 기록을 되찾을 수 있어. 다른 데 적어 둬."),
            Note("⚠ 이 코드를 아는 사람은 대화를 다 볼 수 있어."),
            Row(Button("복사", () =>
            {
                try
                {
                    Clipboard.SetText(code.Text);
                    Toast.Show("복구 코드를 복사했어");
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    Notice.Warn(dialog, "복사를 못 했어. 딴 프로그램이 클립보드를 쥐고 있나 봐");
                }
            }), Button("뒤로", Home, true)));
    }

    private void AskCode()
    {
        var code = new FxTextField { PromptText = "복구 코드", MinWidth = TextWidth, MaxWidth = TextWidth };
        Fill(Note("전에 적어 둔 복구 코드를 넣어 줘. 이 PC 의 대화와 할 일은 되찾은 것으로 바뀌고, 지금 것은 사본으로 남겨 둘게."), code,
            Row(Button("되찾기", () => Try(async () =>
            {
                if (SyncKey.Parse(code.Text) is not { } key)
                    throw new SyncException("코드가 안 맞아. 빠지거나 틀린 글자가 없는지 봐 줘");
                await sync.Recover(LiveSync.Address!, key);
                Home();
            }), true), Button("뒤로", Home)));
        code.Focus();
    }

    private void Unlink()
    {
        var choice = Notice.Ask(dialog, "폰이랑 연결을 끊을게. 이 PC 의 기록은 그대로 남아.\n서버에 올려 둔 기록도 지울까? 지우면 폰도 끊기고 복구 코드도 못 써.",
            "이 PC 만 끊기", "서버 기록도 지우기", "취소");
        if (choice is 0 or 1)
            Try(async () =>
            {
                await sync.Unlink(choice == 1);
                Home();
            });
    }

    /// <summary>서버를 기다리는 일. 안 되면 까닭을 알려 준다</summary>
    private async void Try(Func<Task> work)
    {
        if (busy)
            return;
        busy = true;
        page.IsEnabled = false;
        try
        {
            await work();
        }
        catch (Exception e)
        {
            Home();
            if (dialog.IsVisible)
                Notice.Warn(dialog, e.Message);
        }
        finally
        {
            busy = false;
            page.IsEnabled = true;
        }
    }

    private FxButton Close()
    {
        var close = new FxButton("닫기", "dialog-button") { IsCancel = true };
        close.Click += dialog.Close;
        return close;
    }

    private static FxButton Button(string text, Action click, bool primary = false)
    {
        var button = new FxButton(text, primary ? "dialog-button-primary" : "dialog-button") { IsDefault = primary };
        button.Click += click;
        return button;
    }

    private static FxHBox Row(params UIElement[] buttons)
    {
        var row = new FxHBox(8) { Alignment = Pos.CenterRight };
        row.Add(buttons);
        return row;
    }

    private static FxLabel Note(string text) => new(text, "dialog-path-label") { WrapText = true, MaxWidth = TextWidth };
}
