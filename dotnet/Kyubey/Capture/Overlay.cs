
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Kyubey.Capturing;

/// <summary>
/// 화면을 찍어놓고 그 위에 덮는 자르기 판 (Java 판 Overlay).
/// 누른 순간의 화면을 한 장 찍어 그대로 깔고 그 위에 어둡게 덮는다 — 고르는 동안 뒤에서 뭐가 움직여도 본 그대로 잘리게.
/// 창은 모니터 전부를 장치 픽셀로 덮고, 찍은 그림을 창 크기에 맞춰 늘려 깐다. 자를 땐 그 비율만큼 되돌려 원본 픽셀 그대로.
/// </summary>
internal sealed partial class Overlay
{
    private const double MinDrag = 6;
    private const double HintGap = 20;
    private const string Cross = "#ff69a0";
    private const string Pointer = "255, 181, 217";
    private const int PointerWidth = 2;

    public enum Grab { Image, Text }

    public enum Then { Search, Copy }

    public sealed record Shot(BitmapSource Image, Grab Grab, Then Then);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private Grab grab = Grab.Image;
    private Then then = Then.Copy;

    private readonly Rectangle selection = new() { Fill = Brushes.Transparent, StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
    private readonly FxLabel size = new("", "capture-size") { Visibility = Visibility.Collapsed };
    private readonly FxLabel grabImage = Option("📷 이미지");
    private readonly FxLabel grabText = Option("🔤 텍스트");
    private readonly FxLabel thenSearch = Option("🔍 복사 + 검색");
    private readonly FxLabel thenCopy = Option("📋 복사만");
    private FxVBox? hintBox;
    private Point pointer;
    private Point anchor;
    private bool dragging;
    private bool done;
    private readonly Path dim = new() { Fill = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)) };
    private Canvas root = new();
    private double width;
    private double height;
    private Rect picked;

    /// <summary>자르기 판을 띄운다. 다 고르면 onDone, Esc 나 오른쪽 클릭으로 그만두면 onCancel (둘 중 하나만)</summary>
    public static void Open(Action<Shot> onDone, Action onCancel)
    {
        var area = Forms.SystemInformation.VirtualScreen;
        var shot = Grab_(area);
        new Overlay().Show(area, shot, Forms.Cursor.Position, onDone, onCancel);
    }

    /// <summary>모니터 전부를 장치 픽셀 그대로 찍는다</summary>
    private static BitmapSource Grab_(Drawing.Rectangle area)
    {
        using var bitmap = new Drawing.Bitmap(area.Width, area.Height, Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Drawing.Graphics.FromImage(bitmap))
            g.CopyFromScreen(area.Left, area.Top, 0, 0, area.Size, Drawing.CopyPixelOperation.SourceCopy);
        var data = bitmap.LockBits(new Drawing.Rectangle(0, 0, area.Width, area.Height), Drawing.Imaging.ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            var source = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null, data.Scan0, data.Stride * area.Height, data.Stride);
            source.Freeze();
            return source;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private void Show(Drawing.Rectangle area, BitmapSource shot, Drawing.Point mouse, Action<Shot> onDone, Action onCancel)
    {
        var stage = new FxStage
        {
            SizeToContent = SizeToContent.Manual,
            Topmost = true,
            ShowActivated = true,
            Background = Brushes.Black,
            AllowsTransparency = false,
            OnEscape = () => true,
        };
        stage.ShowInTaskbar = false;
        selection.Stroke = new SolidColorBrush(CssValues.ColorOf(StyleSheets.Swap(Cross)) ?? Colors.HotPink);

        var image = new Image { Source = shot, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        root = new Canvas { Background = Brushes.Black, Focusable = true, ClipToBounds = true };
        root.Children.Add(image);
        root.Children.Add(dim);
        root.Children.Add(selection);
        root.Children.Add(size);
        root.Children.Add(Hints());
        root.Cursor = Crosshair(CssValues.ColorOf("rgb(" + StyleSheets.Swap(Pointer) + ")") ?? Colors.Pink);
        stage.Content = root;

        void Cancel()
        {
            if (done)
                return;
            done = true;
            stage.Close();
            onCancel();
        }
        void Finish()
        {
            if (done || picked.Width < MinDrag || picked.Height < MinDrag)
                return;
            done = true;
            var cropped = Crop(shot);
            stage.Close();
            onDone(new Shot(cropped, grab, then));
        }

        root.SizeChanged += (_, _) =>
        {
            width = root.ActualWidth;
            height = root.ActualHeight;
            image.Width = width;
            image.Height = height;
            dim.Data = new RectangleGeometry(new Rect(0, 0, width, height));
            Place();
        };
        stage.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape:
                    e.Handled = true;
                    Cancel();
                    break;
                case Key.X:
                    e.Handled = true;
                    grab = grab == Grab.Image ? Grab.Text : Grab.Image;
                    RefreshHints();
                    break;
                case Key.C:
                    e.Handled = true;
                    then = then == Then.Search ? Then.Copy : Then.Search;
                    RefreshHints();
                    break;
            }
        };
        root.MouseMove += (_, e) =>
        {
            Follow(e.GetPosition(root));
            if (dragging)
                Track(e.GetPosition(root));
        };
        root.MouseRightButtonDown += (_, e) =>
        {
            e.Handled = true;
            Cancel();
        };
        root.MouseLeftButtonDown += (_, e) =>
        {
            var at = e.GetPosition(root);
            Follow(at);
            anchor = at;
            dragging = true;
            root.CaptureMouse();
            Track(at);
        };
        root.MouseLeftButtonUp += (_, _) =>
        {
            if (!dragging)
                return;
            dragging = false;
            root.ReleaseMouseCapture();
            if (picked.Width < MinDrag || picked.Height < MinDrag)
            {
                selection.Visibility = Visibility.Collapsed;
                size.Visibility = Visibility.Collapsed;
                dim.Data = new RectangleGeometry(new Rect(0, 0, width, height));
                return;
            }
            Finish();
        };
        stage.Deactivated += (_, _) =>
        {
            // 딴 창으로 넘어가면 판을 접는다 — 덮인 채로 남으면 화면을 못 쓴다
            if (!done && !dragging)
                Cancel();
        };

        RefreshHints();
        // 창을 띄우기 전에 자리부터 장치 픽셀로 잡는다 — 배율이 섞여 있어도 화면 전체를 그대로 덮게
        stage.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(stage).Handle;
            SetWindowPos(hwnd, new IntPtr(-1), area.Left, area.Top, area.Width, area.Height, 0x0040);
        };
        stage.Left = area.Left;
        stage.Top = area.Top;
        stage.Width = 100;
        stage.Height = 100;
        stage.Loaded += (_, _) =>
        {
            var from = PresentationSource.FromVisual(root)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var screenTopLeft = root.PointToScreen(new Point(0, 0));
            pointer = from.Transform(new Point(mouse.X - screenTopLeft.X, mouse.Y - screenTopLeft.Y));
            Place();
            stage.Activate();
            root.Focus();
            Keyboard.Focus(root);
            Win.Foreground.Force(new WindowInteropHelper(stage).Handle);
        };
        stage.Show();
    }

    private void Track(Point at)
    {
        var minX = Math.Max(0, Math.Min(anchor.X, at.X));
        var minY = Math.Max(0, Math.Min(anchor.Y, at.Y));
        var maxX = Math.Min(width, Math.Max(anchor.X, at.X));
        var maxY = Math.Min(height, Math.Max(anchor.Y, at.Y));
        picked = new Rect(minX, minY, maxX - minX, maxY - minY);

        Canvas.SetLeft(selection, minX);
        Canvas.SetTop(selection, minY);
        selection.Width = picked.Width;
        selection.Height = picked.Height;
        selection.Visibility = Visibility.Visible;

        // 고른 자리만 원래 밝기로 — 어두운 판에서 그 자리를 오려낸다
        var holes = new GeometryGroup { FillRule = FillRule.EvenOdd };
        holes.Children.Add(new RectangleGeometry(new Rect(0, 0, width, height)));
        holes.Children.Add(new RectangleGeometry(picked));
        dim.Data = holes;

        size.Text = Math.Round(picked.Width) + " × " + Math.Round(picked.Height);
        size.Visibility = Visibility.Visible;
        Canvas.SetLeft(size, minX);
        Canvas.SetTop(size, minY > 26 ? minY - 26 : minY + 4);
    }

    /// <summary>화면에 보이는 사각형을 원본 픽셀 좌표로 되돌려 잘라낸다</summary>
    private BitmapSource Crop(BitmapSource shot)
    {
        var scaleX = shot.PixelWidth / Math.Max(1, width);
        var scaleY = shot.PixelHeight / Math.Max(1, height);
        var x = (int)Math.Round(picked.X * scaleX);
        var y = (int)Math.Round(picked.Y * scaleY);
        var w = (int)Math.Round(picked.Width * scaleX);
        var h = (int)Math.Round(picked.Height * scaleY);
        x = Math.Clamp(x, 0, shot.PixelWidth - 1);
        y = Math.Clamp(y, 0, shot.PixelHeight - 1);
        w = Math.Clamp(w, 1, shot.PixelWidth - x);
        h = Math.Clamp(h, 1, shot.PixelHeight - y);
        var cropped = new CroppedBitmap(shot, new Int32Rect(x, y, w, h));
        // 클립보드 · 인코더가 뒤에서도 읽을 수 있게 한 벌 떠서 얼린다
        var copy = new WriteableBitmap(cropped);
        copy.Freeze();
        return copy;
    }

    private FxVBox Hints()
    {
        var title = new FxLabel("드래그해서 자를 곳 고르기 · Esc / 오른쪽 클릭 으로 그만두기", "capture-hint-title");
        var grabRow = new FxHBox(8, KeyCap("X"), grabImage, grabText) { Alignment = Pos.CenterLeft };
        var thenRow = new FxHBox(8, KeyCap("C"), thenSearch, thenCopy) { Alignment = Pos.CenterLeft };
        var box = Css.Add(new FxVBox(8, title, grabRow, thenRow) { Alignment = Pos.CenterLeft }, "capture-hint");
        box.Padding = new Thickness(18, 14, 18, 14);
        box.IsHitTestVisible = false;
        box.SizeChanged += (_, _) => Place();
        hintBox = box;
        return box;
    }

    private void Follow(Point at)
    {
        pointer = at;
        Place();
    }

    /// <summary>안내판을 마우스 오른쪽 아래에. 모자라면 반대쪽으로 넘긴다</summary>
    private void Place()
    {
        if (hintBox == null)
            return;
        var w = hintBox.ActualWidth;
        var h = hintBox.ActualHeight;
        var x = pointer.X + HintGap;
        var y = pointer.Y + HintGap;
        if (x + w > width)
            x = pointer.X - HintGap - w;
        if (y + h > height)
            y = pointer.Y - HintGap - h;
        Canvas.SetLeft(hintBox, Math.Max(0, Math.Min(x, width - w)));
        Canvas.SetTop(hintBox, Math.Max(0, Math.Min(y, height - h)));
    }

    private static FxLabel KeyCap(string text) => new(text, "capture-key");

    private static FxLabel Option(string text) => new(text, "capture-option");

    private void RefreshHints()
    {
        thenSearch.Text = grab == Grab.Image ? "🔍 복사 + 렌즈 검색" : "🔍 복사 + 구글 검색";
        Css.Toggle(grabImage, "capture-on", grab == Grab.Image);
        Css.Toggle(grabText, "capture-on", grab == Grab.Text);
        Css.Toggle(thenSearch, "capture-on", then == Then.Search);
        Css.Toggle(thenCopy, "capture-on", then == Then.Copy);
    }

    /// <summary>연한 테마 색 십자 커서를 직접 그린다 (.cur 를 메모리에 굽는다). 한가운데는 비워둔다</summary>
    private static Cursor Crosshair(Color color)
    {
        const int size = 32;
        const int mid = size / 2;
        var pixels = new byte[size * size * 4];
        void Set(int x, int y)
        {
            // .cur 의 비트맵은 아래에서 위로 쌓인다
            var i = ((size - 1 - y) * size + x) * 4;
            pixels[i] = color.B;
            pixels[i + 1] = color.G;
            pixels[i + 2] = color.R;
            pixels[i + 3] = 255;
        }
        for (var i = 0; i < size; i++)
        {
            if (Math.Abs(i - mid) < 3)
                continue;
            for (var t = 0; t < PointerWidth; t++)
            {
                Set(i, mid + t);
                Set(mid + t, i);
            }
        }
        for (var x = 0; x < PointerWidth; x++)
            for (var y = 0; y < PointerWidth; y++)
                Set(mid + x, mid + y);

        using var stream = new System.IO.MemoryStream();
        using (var w = new System.IO.BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            var mask = new byte[size * size / 8];
            var bitmapSize = 40 + pixels.Length + mask.Length;
            // ICONDIR (type 2 = 커서)
            w.Write((short)0);
            w.Write((short)2);
            w.Write((short)1);
            // ICONDIRENTRY — 커서는 색 판 · 평면 자리에 핫스팟을 적는다
            w.Write((byte)size);
            w.Write((byte)size);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((short)mid);
            w.Write((short)mid);
            w.Write(bitmapSize);
            w.Write(6 + 16);
            // BITMAPINFOHEADER (높이는 그림 + 마스크라 두 배)
            w.Write(40);
            w.Write(size);
            w.Write(size * 2);
            w.Write((short)1);
            w.Write((short)32);
            w.Write(0);
            w.Write(pixels.Length + mask.Length);
            w.Write(0);
            w.Write(0);
            w.Write(0);
            w.Write(0);
            w.Write(pixels);
            w.Write(mask);
        }
        stream.Position = 0;
        try
        {
            return new Cursor(stream);
        }
        catch (Exception)
        {
            return Cursors.Cross;
        }
    }
}
