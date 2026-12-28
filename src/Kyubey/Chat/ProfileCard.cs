using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Chat;

/// <summary>
/// 멤버를 누르면 그 옆에 뜨는 프로필 카드 (Java 판 ProfileCard 그대로) — 위 띠에 프로필 사진이 걸치고, 밑에 닉네임과 상태 메시지.
/// 딴 데를 누르거나 Esc 면 닫힌다. 사진을 누르면 크게 뜬다.
/// 내 카드는 "프로필 편집" 을 누르면 칸으로 바뀌고, 띠 위에 색 고르는 단추가 뜬다. 저장을 눌러야 남는다.
/// </summary>
public sealed class ProfileCard
{
    private const double Width = 240;
    private const double BannerHeight = 56;
    private const double AvatarSize = 76;
    private const double Gap = 8;
    private const int ImageHeight = 256;
    private const string DefaultBanner = "#ff69a0";

    private readonly FrameworkElement anchor;
    private readonly Action onClose;
    private readonly FxStage card = new() { ShowActivated = true };
    private readonly FxStack banner = new();
    private readonly FxStack ring = new();
    private readonly FxVBox details = new(6);
    private readonly FxLabel hint = new("사진을 눌러서 바꿔", "profile-caption");
    private Action onEnter;
    private bool choosing;

    private ProfileCard(FrameworkElement anchor, Action onClose)
    {
        this.anchor = anchor;
        this.onClose = onClose;
        onEnter = card.Close;
    }

    /// <summary>상대 카드. zoom 은 Avatar 와 같다</summary>
    public static void Show(FrameworkElement anchor, ChatProfile profile, ImageSource? image, string name, string status, double zoom, Action onClose)
    {
        var card = new ProfileCard(anchor, onClose);
        card.ring.Children.Clear();
        card.ring.Add(Avatar(image, name, AvatarSize, zoom));
        card.EnlargeOnClick(image);
        card.PaintBanner(profile.Banner);
        card.ShowDetails(name, status, null);
        card.Open();
    }

    /// <summary>내 카드. 닫기 전에 고친 걸 설정에 남긴다</summary>
    public static void ShowMine(FrameworkElement anchor, Action onClose)
    {
        var card = new ProfileCard(anchor, onClose);
        card.ViewMine();
        card.Open();
    }

    private void ShowDetails(string name, string status, UIElement? extra)
    {
        var nameLabel = new FxLabel(name, "profile-name");
        var caption = new FxLabel("상태 메시지", "profile-caption");
        var statusLabel = new FxLabel(string.IsNullOrWhiteSpace(status) ? "아직 상태 메시지가 없어" : status, "profile-status") { WrapText = true };
        details.Children.Clear();
        details.Add(nameLabel, caption, statusLabel);
        if (extra != null)
            details.Add(extra);
    }

    private void ViewMine()
    {
        var settings = Settings.Load();
        var name = DisplayName(settings.MyName);
        var image = Picture(settings.MyImage);
        ring.Children.Clear();
        ring.Add(Avatar(image, name, AvatarSize, 1));
        EnlargeOnClick(image);
        PaintBanner(settings.MyBanner);
        banner.Children.Clear();
        hint.Visibility = Visibility.Hidden;
        details.ClearValue(FrameworkElement.MinHeightProperty);

        var edit = new FxButton("프로필 편집", "dialog-button") { Focusable = false, MaxWidth = double.MaxValue, Margin = new Thickness(0, 6, 0, 0) };
        edit.Click += () => EditMine(settings);
        ShowDetails(name, settings.MyStatus, edit);
        onEnter = card.Close;
    }

    private void EnlargeOnClick(ImageSource? image)
    {
        ring.Cursor = image == null ? Cursors.Arrow : Cursors.Hand;
        ring.Tag = image;
    }

    private void PaintBanner(string hex) => Css.SetInline(banner, string.IsNullOrWhiteSpace(hex) ? null : "-fx-background-color: " + hex + ";");

    private FrameworkElement BannerTools(string start, Action<string> onPick)
    {
        var basic = CssValues.ColorOf(StyleSheets.Swap(DefaultBanner)) ?? Colors.HotPink;
        var picker = new FxColorPicker(CssValues.ColorOf(start) is { } c && !string.IsNullOrWhiteSpace(start) ? c : basic) { Width = 56, Focusable = false };
        picker.Changed += color => onPick(FxColorPicker.Hex(color));
        var reset = new FxButton("×", "profile-banner-clear") { Focusable = false };
        reset.Click += () =>
        {
            picker.Value = basic;
            onPick("");
        };
        return new FxHBox(4, picker, reset) { Alignment = Pos.CenterRight, Margin = new Thickness(0, 0, 10, 0), HorizontalAlignment = HorizontalAlignment.Right };
    }

    private void EditMine(Settings settings)
    {
        var image = settings.MyImage;
        var color = settings.MyBanner;
        var name = new FxTextField(settings.MyName, "profile-input") { PromptText = "나" };
        var status = new FxTextField(settings.MyStatus, "profile-input") { PromptText = "상태 메시지를 적어봐" };

        ring.Cursor = Cursors.Hand;
        ring.Tag = new Action(() =>
        {
            var chooser = new Microsoft.Win32.OpenFileDialog { Filter = ChatImage.Filter };
            choosing = true;
            var ok = chooser.ShowDialog(card) == true;
            choosing = false;
            card.Activate();
            if (!ok)
                return;
            image = chooser.FileName;
            ring.Children.Clear();
            ring.Add(Avatar(Picture(image), DisplayName(name.Text), AvatarSize, 1));
        });

        void Save()
        {
            Settings.SaveMyProfile(name.Text.Trim(), image, status.Text.Trim(), color);
            ViewMine();
        }
        var cancel = new FxButton("취소", "dialog-button") { Focusable = false };
        cancel.Click += ViewMine;
        var save = new FxButton("저장", "dialog-button-primary") { Focusable = false };
        save.Click += Save;
        var buttons = new FxHBox(6, cancel, save) { Alignment = Pos.CenterRight, Margin = new Thickness(0, 6, 0, 0) };

        banner.Children.Clear();
        banner.Add(BannerTools(color, hex =>
        {
            color = hex;
            PaintBanner(hex);
        }));
        hint.Visibility = Visibility.Visible;
        details.MinHeight = details.ActualHeight;
        var gap = new FxRegion();
        FxBox.SetGrow(gap, true);
        details.Children.Clear();
        details.Add(name, status, gap, buttons);
        onEnter = Save;
        card.Dispatcher.BeginInvoke(() => name.Focus());
    }

    /// <summary>비어 있으면 "나"</summary>
    public static string DisplayName(string? name) => string.IsNullOrWhiteSpace(name) ? "나" : name.Trim();

    /// <summary>프로필 사진 파일을 읽는다. 안 골랐거나 못 읽으면 null</summary>
    public static BitmapSource? Picture(string? path)
    {
        var full = Paths.Resolve(path);
        if (full.Length == 0 || !File.Exists(full))
            return null;
        return FxImages.Load(full, ImageHeight);
    }

    /// <summary>
    /// 동그란 프로필 사진. 그림이 없으면 이름 첫 글자. 사진은 위쪽 가운데를 정사각형으로 자른다 (얼굴이 위에 있다).
    /// zoom 은 짧은 변 중 쓸 비율 — 세워둔 캐릭터 그림은 몸까지 나와서 1 보다 작게 준다.
    /// </summary>
    public static FxStack Avatar(ImageSource? image, string name, double size, double zoom)
    {
        var back = Css.Add(new Ellipse { Width = size, Height = size, Fill = Brushes.LightPink }, "profile-avatar-back");
        var box = new FxStack(back) { Width = size, Height = size };
        if (image is not BitmapSource bitmap || bitmap.PixelWidth <= 0)
        {
            var first = name.Length == 0 ? "?" : char.IsSurrogate(name[0]) && name.Length > 1 ? name[..2] : name[..1];
            var letter = new FxLabel(first, "profile-avatar-letter") { Alignment = Pos.Center };
            Css.SetInline(letter, "-fx-font-size: " + Math.Round(size * 0.45) + "px;");
            box.Add(letter);
            return box;
        }
        var side = Math.Min(bitmap.PixelWidth, bitmap.PixelHeight) * zoom;
        var crop = new CroppedBitmap(bitmap, new Int32Rect((int)((bitmap.PixelWidth - side) / 2), 0, Math.Max(1, (int)side), Math.Max(1, (int)side)));
        var view = FxImages.View(crop, size, size);
        view.Stretch = Stretch.Fill;
        view.Clip = new EllipseGeometry(new Point(size / 2, size / 2), size / 2, size / 2);
        box.Add(view);
        return box;
    }

    private void Open()
    {
        card.Owner = Window.GetWindow(anchor);
        Css.Add(ring, "profile-ring");
        ring.HorizontalAlignment = HorizontalAlignment.Left;
        ring.VerticalAlignment = VerticalAlignment.Top;
        ring.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            switch (ring.Tag)
            {
                case Action pick:
                    pick();
                    break;
                case ImageSource image:
                    choosing = true;
                    ChatImage.Popup(card, image);
                    choosing = false;
                    card.Activate();
                    break;
            }
        };
        Css.Add(banner, "profile-banner");
        banner.MinHeight = BannerHeight;
        details.Padding = new Thickness(16, 0, 16, 16);

        hint.IsHitTestVisible = false;
        hint.Visibility = Visibility.Hidden;
        FxStack.SetAlignment(hint, Pos.BottomLeft);
        hint.Margin = new Thickness(AvatarSize + 6 + 2, 0, 0, 6);
        var head = new FxStack(ring, hint) { Margin = new Thickness(14, -AvatarSize / 2 - 8 - 3, 0, 0) };

        var root = Css.Add(new FxVBox(8, banner, head, details) { Alignment = Pos.TopLeft }, "dialog-root", "profile-card");
        root.Width = Width;
        root.ClipToBounds = false;

        card.Root = root;
        card.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                card.Close();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                onEnter();
            }
        };
        card.Deactivated += (_, _) =>
        {
            if (choosing || card.OwnedWindows.Count > 0)
                return;
            card.Dispatcher.BeginInvoke(() =>
            {
                if (!card.IsActive && !choosing && card.OwnedWindows.Count == 0)
                    card.Close();
            });
        };
        card.Closed += (_, _) => onClose();
        card.ContentRendered += (_, _) =>
        {
            Place();
            root.Focusable = true;
            root.FocusVisualStyle = null;
            root.Focus();
        };
        card.SizeChanged += (_, _) => Place();
        card.Show();
    }

    /// <summary>누른 줄 왼쪽에 세우고, 화면 밖으로 안 나가게 민다</summary>
    private void Place()
    {
        if (PresentationSource.FromVisual(anchor) == null)
            return;
        var device = anchor.PointToScreen(new Point(0, 0));
        var at = PresentationSource.FromVisual(anchor)!.CompositionTarget!.TransformFromDevice.Transform(device);
        var screen = SystemParameters.WorkArea;
        card.Left = Math.Max(screen.Left, at.X - card.ActualWidth - Gap);
        card.Top = Math.Max(screen.Top, Math.Min(screen.Bottom - card.ActualHeight, at.Y));
    }
}
