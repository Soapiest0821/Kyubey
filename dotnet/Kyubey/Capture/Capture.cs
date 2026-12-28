using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kyubey.Fx;
using Kyubey.Llm;
using Kyubey.Ui;

namespace Kyubey.Capturing;

/// <summary>
/// 화면 자르기 한 판의 진행을 맡는다 (Win+Alt+Z, 또는 "캡쳐" 명령어 — Java 판 Capture).
/// 1. 자르기 판(Overlay)을 띄운다 — 드래그로 고르고 X · C 로 뭘 할지 정한다
/// 2. 고른 걸 클립보드에 얹는다 (그림이든, 읽어낸 글자든)
/// 3. 검색이 켜져 있으면 브라우저까지 열어준다
/// 위젯 창은 건드리지 않는다. 네트워크를 타는 일(렌즈 · OCR)은 전부 뒤에서 돌린다.
/// </summary>
public static class Capture
{
    private const int QueryLimit = 300;
    private const int PreviewChars = 40;

    /// <summary>판이 한 번에 하나만 뜨게</summary>
    private static bool busy;

    private static readonly HashSet<string> imageExts = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp" };

    /// <summary>자르기 한 판을 시작한다. 화면 스레드에서 부른다</summary>
    public static void Start(ILlmClient? llm)
    {
        if (busy)
            return;
        busy = true;
        void Freed() => busy = false;
        try
        {
            Overlay.Open(shot =>
            {
                Freed();
                Act(shot, llm);
            }, Freed);
        }
        catch (Exception e)
        {
            Freed();
            Notice.Warn(null, "화면을 못 찍었어\n\n" + e.Message);
        }
    }

    /// <summary>
    /// 클립보드에 그림이 있으면 구글 렌즈로 보낸다 (입력창에서 Ctrl+V). 글자가 같이 있으면 손대지 않는다.
    /// 그림이 있어서 렌즈로 보냈으면 true
    /// </summary>
    public static bool PasteToLens()
    {
        var image = ClipboardImage();
        if (image == null)
            return false;
        byte[] png;
        try
        {
            png = Png(image);
        }
        catch (Exception e)
        {
            Notice.Warn(null, "붙여넣은 그림을 옮겨 담다가 실패했어\n\n" + e.Message);
            return true;
        }
        Lens(png);
        return true;
    }

    private static BitmapSource? ClipboardImage()
    {
        try
        {
            if (Clipboard.ContainsText())
                return null;
            if (Clipboard.ContainsImage())
                return Clipboard.GetImage();
            if (Clipboard.ContainsFileDropList())
            {
                foreach (var file in Clipboard.GetFileDropList())
                {
                    if (file == null || !imageExts.Contains(Path.GetExtension(file)))
                        continue;
                    if (FxImages.Load(file) is { } image)
                        return image;
                }
            }
        }
        catch (Exception)
        {
        }
        return null;
    }

    private static void Act(Overlay.Shot shot, ILlmClient? llm)
    {
        byte[] png;
        try
        {
            png = Png(shot.Image);
        }
        catch (Exception e)
        {
            Notice.Warn(null, "잘라낸 그림을 옮겨 담다가 실패했어\n\n" + e.Message);
            return;
        }

        if (shot.Grab == Overlay.Grab.Image)
        {
            Put(shot.Image);
            if (shot.Then == Overlay.Then.Copy)
            {
                Toast.Show("잘라낸 그림을 클립보드에 복사했어!");
                return;
            }
            Lens(png);
            return;
        }

        if (llm == null || !llm.IsReady)
        {
            Notice.Warn(null, "글자 읽기는 Gemini 를 쓰는데 지금은 못 불러\n\n" + (llm == null ? "LLM 이 아예 안 붙어 있어" : llm.UnavailableReason));
            return;
        }
        Ocr(png, shot.Then, llm);
    }

    private static async void Lens(byte[] png)
    {
        var close = Toast.Progress("구글 렌즈로 보내는 중…");
        try
        {
            var page = await Task.Run(() => Capture_Lens.Handoff(png));
            Browser.Open(page);
            close();
            Toast.Show("구글 렌즈로 보냈어! (그림은 클립보드에도 있어)");
        }
        catch (Exception)
        {
            Browser.Open(Capture_Lens.UploadPage);
            close();
            Toast.Show("렌즈로 바로 못 보냈어. 열어둔 페이지에 Ctrl+V 로 붙여넣어!");
        }
    }

    private static async void Ocr(byte[] png, Overlay.Then then, ILlmClient llm)
    {
        var close = Toast.Progress("글자 읽는 중…");
        try
        {
            var text = (await Task.Run(() => llm.Ocr(png)))?.Trim() ?? "";
            close();
            if (text.Length == 0)
            {
                Toast.Show("읽을 만한 글자가 안 보였어");
                return;
            }
            if (then == Overlay.Then.Search)
                Browser.Open(Capture_Lens.GoogleSearch(text.Length > QueryLimit ? text[..QueryLimit] : text));
            Put(text);
            Toast.Show("글자를 복사했어: " + Preview(text));
        }
        catch (Exception e)
        {
            close();
            Notice.Warn(null, "글자를 못 읽었어\n\n" + e.Message);
        }
    }

    private static string Preview(string text)
    {
        var line = Regex.Replace(text, @"\s+", " ").Trim();
        return line.Length > PreviewChars ? line[..PreviewChars] + "…" : line;
    }

    // ── 클립보드 · PNG (Java 판 Clip · Png) ──

    private static void Put(BitmapSource image)
    {
        try
        {
            Clipboard.SetImage(image);
        }
        catch (Exception)
        {
        }
    }

    private static void Put(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>알파를 떼고 PNG 로 굽는다 — 화면을 찍은 거라 투명한 데가 없다</summary>
    internal static byte[] Png(BitmapSource image)
    {
        var opaque = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(opaque));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}

/// <summary>
/// 잘라낸 그림을 구글 렌즈로 넘긴다 (Java 판 Lens). 우리가 직접 올리지 않고 브라우저가 올리게 한다 —
/// 렌즈 결과(AI 모드)가 올린 쪽 세션에 묶여 있어서. 그림을 품은 HTML 한 장을 임시로 써두고 기본 브라우저로 연다.
/// </summary>
internal static class Capture_Lens
{
    private const string Upload = "https://lens.google.com/v3/upload?hl=ko";
    public const string UploadPage = "https://lens.google.com/upload?hl=ko";
    private static readonly TimeSpan keep = TimeSpan.FromMinutes(5);
    private const string Prefix = "widget-lens-";

    public static string Handoff(byte[] png)
    {
        Sweep();
        var page = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N") + ".html");
        File.WriteAllText(page, Html(png), new UTF8Encoding(false));
        return new Uri(page).AbsoluteUri;
    }

    private static string Html(byte[] png)
    {
        var image = Convert.ToBase64String(png);
        var action = Upload + "&st=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        const string template = """
            <!doctype html>
            <html lang="ko">
            <head>
            <meta charset="utf-8">
            <title>구글 렌즈로 보내는 중…</title>
            <style>
              body { margin: 0; height: 100vh; display: flex; flex-direction: column;
                     align-items: center; justify-content: center; gap: 18px;
                     background: #14131a; color: #f2eef7; font-family: system-ui, sans-serif; }
              .msg { font-size: 17px; margin: 0; }
              .sub { font-size: 13px; color: #b6adc4; margin: 0; text-align: center; line-height: 1.7; }
              a, button { color: #ff69a0; }
              button { background: none; border: 1px solid #ff69a0; border-radius: 6px;
                       padding: 4px 10px; font: inherit; font-size: 13px; cursor: pointer; }
            </style>
            </head>
            <body>
            <p class="msg">구글 렌즈로 보내는 중…</p>
            <form id="form" method="post" enctype="multipart/form-data" action="ACTION_URL">
              <input type="file" name="encoded_image" id="pick" hidden>
            </form>
            <p class="sub">안 넘어가면 <button id="again" type="button">다시 보내기</button><br>
            그래도 안 되면 <a href="UPLOAD_PAGE">렌즈 업로드 페이지</a>에 Ctrl+V 로 붙여넣어 (그림은 클립보드에 있어)</p>
            <script>
            const PNG = "IMAGE_BASE64";
            function send() {
              const raw = atob(PNG);
              const bytes = new Uint8Array(raw.length);
              for (let i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i);
              const box = new DataTransfer();
              box.items.add(new File([bytes], "capture.png", { type: "image/png" }));
              document.getElementById("pick").files = box.files;
              document.getElementById("form").submit();
            }
            document.getElementById("again").addEventListener("click", send);
            send();
            </script>
            </body>
            </html>
            """;
        return StyleSheets.Swap(template)
            .Replace("ACTION_URL", action)
            .Replace("UPLOAD_PAGE", UploadPage)
            .Replace("IMAGE_BASE64", image);
    }

    private static void Sweep()
    {
        try
        {
            var cutoff = DateTime.Now - keep;
            foreach (var page in Directory.EnumerateFiles(Path.GetTempPath(), Prefix + "*.html"))
            {
                try
                {
                    if (File.GetLastWriteTime(page) < cutoff)
                        File.Delete(page);
                }
                catch (IOException)
                {
                }
            }
        }
        catch (Exception)
        {
        }
    }

    public static string GoogleSearch(string query) => "https://www.google.com/search?q=" + Uri.EscapeDataString(query);
}
