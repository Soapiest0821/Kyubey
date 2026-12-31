using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;
using QRCoder;

namespace Kyubey.Share;

/// <summary>
/// "파일 송신" / "파일 수신" 으로 뜨는 창 (Java 판 ShareDialog) — 같은 와이파이에 있는 폰이랑 파일을 주고받는다.
/// 창에 뜨는 QR 을 폰 카메라로 찍으면 브라우저가 열린다. 창을 닫으면 서버도 같이 내려간다.
/// </summary>
public static class ShareDialog
{
    private const int QrSize = 240;
    private const int LogLimit = 6;

    /// <summary>컴퓨터에 있는 파일을 골라 폰이 받아가게 내건다</summary>
    public static void Send(Window? owner)
    {
        var chooser = new Microsoft.Win32.OpenFileDialog
        {
            Title = "폰으로 보낼 파일 고르기",
            Multiselect = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        if (chooser.ShowDialog(owner) != true || chooser.FileNames.Length == 0)
            return;
        var picked = chooser.FileNames;

        var log = new Log();
        LanShare share;
        try
        {
            share = LanShare.Send(picked, log);
        }
        catch (Exception e)
        {
            Notice.Warn(owner, "파일을 내걸지 못했어 ㅠㅠ\n\n" + e.Message);
            return;
        }
        var what = picked.Length == 1 ? Path.GetFileName(picked[0]) : picked.Length + "개 파일";
        Open(owner, share, log, "📤 파일 송신", what + " — 폰으로 QR 을 찍으면 받아져", null);
    }

    /// <summary>폰에 올리기 화면을 띄워주고, 올라온 파일을 다운로드 폴더에 떨군다</summary>
    public static void Receive(Window? owner)
    {
        string folder;
        try
        {
            folder = Downloads.Dir();
        }
        catch (Exception e)
        {
            Notice.Warn(owner, "다운로드 폴더를 못 찾았어 ㅠㅠ\n\n" + e.Message);
            return;
        }
        var log = new Log();
        LanShare share;
        try
        {
            share = LanShare.Receive(folder, log);
        }
        catch (Exception e)
        {
            Notice.Warn(owner, "받을 준비를 못 했어 ㅠㅠ\n\n" + e.Message);
            return;
        }
        Open(owner, share, log, "📥 파일 수신", "폰에서 QR 을 찍고 파일을 고르면 여기로 온다", folder);
    }

    private static void Open(Window? owner, LanShare share, Log log, string title, string subtitle, string? folder)
    {
        var dialog = new FxStage();
        var heading = new FxLabel(title, "notice-title");
        var sub = Note(subtitle);

        var box = new FxVBox(12, heading, sub, Qr(share.Url, "QR 을 못 그렸어 — 아래 주소를 폰 브라우저에 쳐줘"), new FxLabel(share.Url, "share-url"));
        if (folder != null)
            box.Add(Note("📂 " + folder));

        var close = new FxButton("닫기", "dialog-button-primary") { IsDefault = true, IsCancel = true };
        close.Click += dialog.Close;
        var row = new FxHBox(8) { Alignment = Pos.CenterRight };
        if (folder != null)
        {
            var openFolder = new FxButton("폴더 열기", "dialog-button");
            openFolder.Click += () =>
            {
                try
                {
                    Process.Start("explorer.exe", "\"" + folder + "\"");
                }
                catch (Exception)
                {
                }
            };
            row.Add(openFolder);
        }
        row.Add(close);
        box.Add(log.View(), row);
        Css.Add(box, "dialog-root", "notice-root");
        box.Padding = new Thickness(22);
        box.Alignment = Pos.Center;
        box.MaxWidth = 340;

        dialog.Root = box;
        // 창을 닫는 게 곧 서버를 내리는 것
        dialog.Closed += (_, _) => share.Dispose();
        log.Dispatcher = dialog.Dispatcher;
        dialog.ShowAndWait(owner);
    }

    /// <summary>QR 그림. 못 그렸으면 failed 를 띄운다</summary>
    internal static FrameworkElement Qr(string url, string failed = "QR 을 못 그렸어 ㅠㅠ")
    {
        var image = QrImage(url);
        if (image == null)
            return Note(failed);
        var view = new Image { Source = image, Width = QrSize, Height = QrSize, Stretch = Stretch.Uniform };
        // QR 은 칸이 딱 떨어져야 잘 잡힌다 — 부드럽게 늘리면 경계가 번진다
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.NearestNeighbor);
        var frame = Css.Add(new FxVBox(view) { Alignment = Pos.Center }, "share-qr");
        frame.Padding = new Thickness(10);
        frame.HorizontalAlignment = HorizontalAlignment.Center;
        return frame;
    }

    /// <summary>검은 무늬 / 흰 바탕 QR. 둘레 여백은 두 칸 (화면에서 찍는 거라 표준 네 칸까지 안 둔다)</summary>
    internal static BitmapSource? QrImage(string text)
    {
        try
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.L, true);
            var matrix = data.ModuleMatrix;
            const int quiet = 4;
            const int margin = 2;
            var n = matrix.Count - 2 * (quiet - margin);
            var pixels = new byte[n * n];
            for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                    pixels[y * n + x] = matrix[y + quiet - margin][x + quiet - margin] ? (byte)0 : (byte)255;
            var bitmap = BitmapSource.Create(n, n, 96, 96, PixelFormats.Gray8, null, pixels, n);
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static FxLabel Note(string text) => new(text, "dialog-path-label") { WrapText = true, MaxWidth = 300 };

    /// <summary>창 아래쪽에 쌓이는 소식들. LanShare 는 뒤 스레드에서 알려주니 화면 스레드로 넘긴다</summary>
    private sealed class Log : LanShare.IListener
    {
        private readonly FxLabel now = new("폰이 찍기를 기다리는 중…", "share-status") { WrapText = true, MaxWidth = 300, MinHeight = 34 };
        private readonly FxVBox lines = new(3) { Alignment = Pos.CenterLeft };
        public System.Windows.Threading.Dispatcher? Dispatcher;

        public FrameworkElement View() => new FxVBox(6, now, lines) { Alignment = Pos.CenterLeft, MinWidth = 300 };

        private void Ui(Action action) => Dispatcher?.BeginInvoke(action);

        public void OnProgress(string name, long done, long total)
        {
            var head = Shorten(name);
            Ui(() => now.Text = total > 0
                ? $"{head}  {LanShare.Human(done)} / {LanShare.Human(total)}  ({done * 100 / total}%)"
                : $"{head}  {LanShare.Human(done)}");
        }

        public void OnDone(string name, string saved) => Ui(() =>
        {
            now.Text = "다 됐어! 더 주고받으려면 QR 을 또 찍어";
            Add("✅ " + Path.GetFileName(saved), false);
        });

        public void OnFailed(string name, string message) => Ui(() =>
        {
            now.Text = "폰이 찍기를 기다리는 중…";
            Add("⚠ " + name + " — " + message, true);
        });

        private static string Shorten(string name) => name.Length <= 24 ? name : name[..23] + "…";

        private void Add(string text, bool failed)
        {
            lines.Add(new FxLabel(text, failed ? "share-line-fail" : "share-line") { WrapText = true, MaxWidth = 300 });
            while (lines.Children.Count > LogLimit)
                lines.Children.RemoveAt(0);
        }
    }
}
