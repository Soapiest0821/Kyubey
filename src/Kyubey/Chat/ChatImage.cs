using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Chat;

/// <summary>
/// 수다에 보내는 사진 (Java 판 ChatImage). 보낼 때 딱 한 번 낮은 해상도로 읽혀 짧은 설명(caption)을 받아두고,
/// 상대한테는 그 설명 글만 들려준다 (Spoken). 화면에 그릴 그림은 상대 폴더 images\ 에 JPEG 로 줄여 남긴다.
/// 경로는 기록 폴더 기준 상대경로로 적는다 (Paths.Relative).
/// </summary>
public static class ChatImage
{
    /// <summary>사진 줄의 글</summary>
    public const string Text = "[사진]";
    public const string Dir = "images";
    public const string Filter = "그림|*.png;*.jpg;*.jpeg;*.gif;*.bmp";

    private static readonly HashSet<string> exts = new(StringComparer.OrdinalIgnoreCase) { "png", "jpg", "jpeg", "gif", "bmp" };
    private const int MaxEdge = 1024;
    private const int Quality = 85;
    private const double BubbleEdge = 240;
    private const double Corner = 14;
    private const double PopupShare = 0.8;

    /// <summary>상대한테 들려줄 글. 못 읽은 사진은 왔다는 것만. brief 면 문서는 앞부분만</summary>
    public static string Spoken(ChatHistory.Line line, bool brief = false)
    {
        if (line.File != null)
            return ChatFile.Spoken(line, brief);
        if (line.Image == null)
            return line.Text;
        var who = line.Mine ? "상대가" : "내가";
        if (string.IsNullOrWhiteSpace(line.Caption))
            return "[" + who + " 사진을 보냈는데 내용은 안 보임]";
        return "[" + who + " 사진을 보냄: " + line.Caption + "]";
    }

    /// <summary>목록에서 첫 그림 파일. 없으면 null</summary>
    public static string? FirstImage(IEnumerable<string> files) =>
        files.FirstOrDefault(f => exts.Contains(System.IO.Path.GetExtension(f).TrimStart('.')));

    /// <summary>파일에서 읽되 긴 변 MaxEdge 로 줄여서</summary>
    public static BitmapSource? Load(string file)
    {
        try
        {
            return Shrink(Decode(new Uri(Paths.Resolve(file))), MaxEdge);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>받아온 바이트에서 읽되 MaxEdge 로 줄여서</summary>
    public static BitmapSource? Load(byte[] bytes)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(bytes);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            return Shrink(image, MaxEdge);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static BitmapSource Decode(Uri uri)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = uri;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static BitmapSource Shrink(BitmapSource source, int edge)
    {
        var scale = Math.Min(1.0, (double)edge / Math.Max(source.PixelWidth, source.PixelHeight));
        if (scale >= 1)
            return source;
        var t = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        t.Freeze();
        return t;
    }

    /// <summary>그림을 줄여 JPEG 로 dir 에 남기고 파일 자리(뿌리 기준)를 돌려준다. 투명한 데는 흰색으로</summary>
    public static string Save(BitmapSource? image, string dir)
    {
        if (image == null || image.PixelWidth <= 0)
            throw new IOException("그림을 못 읽었어");
        var shrunk = Shrink(image, MaxEdge);
        var w = shrunk.PixelWidth;
        var h = shrunk.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            dc.DrawImage(shrunk, new Rect(0, 0, w, h));
        }
        var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var encoder = new JpegBitmapEncoder { QualityLevel = Quality };
        encoder.Frames.Add(BitmapFrame.Create(target));
        var full = Paths.Resolve(dir);
        Directory.CreateDirectory(full);
        var file = System.IO.Path.Combine(full, Days.NowMs() + ".jpg");
        using (var stream = File.Create(file))
            encoder.Save(stream);
        return Paths.Relative(file);
    }

    /// <summary>
    /// 말풍선 자리에 놓을 그림. 파일이 없어졌으면 null — 부르는 쪽이 글 말풍선으로 그린다.
    /// 오른쪽 클릭 메뉴도 부르는 쪽이 단다 (여기서 달면 수다의 말풍선 메뉴가 가려진다).
    /// </summary>
    public static FrameworkElement? Bubble(ChatHistory.Line line)
    {
        var file = Paths.Resolve(line.Image);
        if (!File.Exists(file))
            return null;
        var image = FxImages.Load(file, (int)(BubbleEdge * 2));
        if (image == null || image.PixelWidth <= 0)
            return null;
        var size = Fit(image, BubbleEdge);
        var box = new FxStack(Rounded(image, size)) { Cursor = System.Windows.Input.Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left };
        box.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Popup(Window.GetWindow(box), file, line.PictureSource);
        };
        return box;
    }

    private static Size Fit(BitmapSource image, double edge)
    {
        var scale = Math.Min(1, edge / Math.Max(image.PixelWidth, image.PixelHeight));
        return new Size(image.PixelWidth * scale, image.PixelHeight * scale);
    }

    private static FrameworkElement Rounded(ImageSource image, Size size)
    {
        var view = FxImages.View(image, size.Width, size.Height);
        view.Stretch = Stretch.Fill;
        view.Clip = new RectangleGeometry(new Rect(0, 0, size.Width, size.Height), Corner, Corner);
        return view;
    }

    /// <summary>사진을 팝업으로 크게 보이고 닫힐 때까지 기다린다</summary>
    public static void Popup(Window? owner, string file, string? source = null)
    {
        var image = FxImages.Load(file);
        if (image != null)
            Popup(owner, image, file, source);
    }

    /// <summary>줄여 읽어둔 그림은 원본으로 다시 읽어 크게 보인다</summary>
    public static void Popup(Window? owner, ImageSource shown)
    {
        if (shown is BitmapImage { UriSource: { IsFile: true } uri })
            Popup(owner, uri.LocalPath);
        else
            Popup(owner, shown, null, null);
    }

    private static void Popup(Window? owner, ImageSource image, string? file, string? source)
    {
        if (image is not BitmapSource bitmap || bitmap.PixelWidth <= 0)
            return;
        var dialog = new FxStage();
        var screen = SystemParameters.WorkArea;
        var scale = Math.Min(1, PopupShare * Math.Min(screen.Width / bitmap.PixelWidth, screen.Height / bitmap.PixelHeight));
        var picture = new FxStack(Rounded(image, new Size(bitmap.PixelWidth * scale, bitmap.PixelHeight * scale)));
        if (file != null)
            OfferOriginal(picture, file, source);
        var close = new FxButton("닫기", "dialog-button-primary") { IsDefault = true };
        close.Click += dialog.Close;
        var buttons = new FxHBox(close) { Alignment = Pos.CenterRight };
        var root = Css.Add(new FxVBox(12, picture, buttons), "dialog-root", "notice-root");
        root.Padding = new Thickness(14);
        dialog.Root = root;
        dialog.ContentRendered += (_, _) => close.Focus();
        dialog.ShowAndWait(owner);
    }

    /// <summary>오른쪽 클릭에 "원본 보기" 하나만 든 메뉴를 단다</summary>
    public static void OfferOriginal(FrameworkElement picture, string file, string? source)
    {
        picture.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var menu = new FxContextMenu(OriginalItem(file, source));
            menu.AddClass("chat-menu");
            menu.ShowAtMouse(picture);
        };
    }

    /// <summary>"원본 보기" — 웹에서 찾은 사진이면 원래 올라온 페이지를, 출처가 없으면 저장된 파일을 연다</summary>
    public static FxMenuItem OriginalItem(string file, string? source) => new("원본 보기", () => Task.Run(() =>
    {
        if (source != null)
        {
            Browser.Open(source);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(Paths.Resolve(file)) { UseShellExecute = true });
        }
        catch (Exception)
        {
        }
    }));

    /// <summary>사진 파일을 지운다</summary>
    public static void Delete(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;
        try
        {
            File.Delete(Paths.Resolve(path));
        }
        catch (IOException)
        {
        }
    }
}
