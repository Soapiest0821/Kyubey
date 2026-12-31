using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Chat;

/// <summary>
/// 수다 화면 오른쪽, 캐릭터 그림 위 빈칸의 탭 — 멤버 · 톡서랍 · 지난 대화 (Java 판 ChatSide).
/// 수다 화면에 들어올 때마다 멤버 탭으로 선다. 고른 탭을 또 누르면 접힌다.
/// 말풍선처럼 포커스를 안 받아서, 탭을 눌러도 입력칸에서 계속 칠 수 있다.
/// </summary>
internal sealed partial class ChatSide : FxVBox
{
    private enum Tab { Members, Drawer, Past }

    private static readonly Dictionary<Tab, string> labels = new()
    {
        [Tab.Members] = "멤버",
        [Tab.Drawer] = "톡서랍",
        [Tab.Past] = "지난 대화",
    };

    private const double AvatarSize = 30;
    private const double Thumb = 62;
    private const double ThumbCorner = 6;
    private const double MascotZoom = 0.82;

    /// <summary>말 속 링크 — 한글이 바로 붙어도 거기서 끊기게 아스키 글자까지만</summary>
    [GeneratedRegex("""https?://[\x21-\x7E-[<>"')\]]]+""")]
    private static partial Regex Link();

    [GeneratedRegex("[.,!?;:]+$")]
    private static partial Regex TrailingPunct();

    private readonly ChatPane chat;
    private readonly Dictionary<Tab, FxToggleButton> tabs = new();
    private readonly FxVBox content = new(4);
    private readonly FxScroll body;
    private Tab? shown;

    public ChatSide(ChatPane chat) : base(6)
    {
        this.chat = chat;
        WindowDrag.SetNoDrag(this, true);
        Background = null;

        var bar = Css.Add(new FxHBox(4) { Alignment = Pos.Center }, "graph-mode");
        foreach (var tab in labels.Keys)
        {
            var button = new FxToggleButton(labels[tab], "graph-mode-button") { Focusable = false, MaxWidth = double.MaxValue };
            FxBox.SetGrow(button, true);
            var t = tab;
            button.Click += () => Show(t == shown ? null : t);
            tabs[tab] = button;
            bar.Add(button);
        }

        content.Padding = new Thickness(6);
        body = new FxScroll(content, "chat-scroll", "chat-side-body") { FitToWidth = true, Visibility = Visibility.Collapsed };
        FxBox.SetGrow(body, true);
        Add(bar, body);
    }

    private void Show(Tab? tab)
    {
        shown = tab;
        foreach (var (t, button) in tabs)
            button.SetSelectedQuiet(t == tab);
        body.Visibility = tab != null ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    /// <summary>멤버 탭이 열린 처음 모습으로</summary>
    public void Reset() => Show(Tab.Members);

    public void RefreshMembers()
    {
        if (shown == Tab.Members)
            Refresh();
    }

    public void RefreshDrawer()
    {
        if (shown == Tab.Drawer)
            Refresh();
    }

    public void Refresh()
    {
        content.Children.Clear();
        switch (shown)
        {
            case Tab.Members:
                DrawMembers();
                break;
            case Tab.Drawer:
                DrawDrawer();
                break;
            case Tab.Past:
                DrawPast();
                break;
        }
        body.ScrollToTop();
        Css.RestyleTree(content);
    }

    // ── 멤버 ──

    private void DrawMembers()
    {
        var settings = Settings.Load();
        var profile = chat.Profile;
        // 받아둔 프사가 없으면 세워둔 그림에서 얼굴 쪽을 잘라 쓴다
        ImageSource? avatar = ChatAvatar.Image(profile);
        var image = avatar ?? SettingsDialog.LoadMascot(profile, settings.MascotImages.GetValueOrDefault(profile.Id));
        var zoom = avatar != null ? 1 : MascotZoom;
        var name = chat.Nickname;
        var status = chat.StatusText;
        var partner = MemberRow(image, name, status, zoom,
            row => ProfileCard.Show(row, profile, image, name, status, zoom, chat.FocusInput));
        partner.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var changing = ChatAvatar.Busy(profile);
            var change = new FxMenuItem(changing ? "프사 바꾸는 중…" : "프사 바꾸기", () => ChangeAvatar(profile)) { Disabled = changing };
            new FxContextMenu(change).ShowAtMouse(partner);
        };
        content.Add(partner);

        var myName = ProfileCard.DisplayName(settings.MyName);
        content.Add(MemberRow(ProfileCard.Picture(settings.MyImage), myName, settings.MyStatus, 1,
            row => ProfileCard.ShowMine(row, () =>
            {
                RefreshMembers();
                chat.FocusInput();
            })));
    }

    /// <summary>상대 프사를 다른 그림으로 바꾼다 (LLM 은 안 부른다)</summary>
    private async void ChangeAvatar(ChatProfile profile)
    {
        if (await ChatAvatar.Change(profile))
            RefreshMembers();
        else
            Toast.Show("다른 프사를 못 찾았어");
    }

    /// <summary>디스코드 멤버 목록처럼 — 프로필 사진, 그 옆에 닉네임과 상태 메시지</summary>
    private static FxHBox MemberRow(ImageSource? image, string name, string status, double zoom, Action<FrameworkElement> onClick)
    {
        var text = new FxVBox(new FxLabel(name, "partner-name")) { Alignment = Pos.CenterLeft, MinWidth = 0 };
        if (!string.IsNullOrWhiteSpace(status))
            text.Add(new FxLabel(status, "chat-side-sub"));
        FxBox.SetGrow(text, true);

        var row = Css.Add(new FxHBox(8, ProfileCard.Avatar(image, name, AvatarSize, zoom), text) { Alignment = Pos.CenterLeft }, "chat-side-row");
        row.Cursor = Cursors.Hand;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick(row);
        };
        return row;
    }

    // ── 톡서랍 ──

    /// <summary>이 대화에 오간 사진 · 파일 · 링크, 최근 것부터. 지운 말은 빼고, 비밀 쪽지 속 링크도 안 꺼낸다</summary>
    private void DrawDrawer()
    {
        var pictures = new List<(string File, string? Source)>();
        var files = new List<ChatHistory.Line>();
        var links = new List<string>();
        var lines = chat.Mind.Lines;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (line.Hidden)
                continue;
            if (line.Image != null)
            {
                var file = Paths.Resolve(line.Image);
                if (File.Exists(file))
                    pictures.Add((file, line.PictureSource));
            }
            else if (line.File != null)
            {
                if (File.Exists(Paths.Resolve(line.File)))
                    files.Add(line);
            }
            else if (!line.Note)
            {
                foreach (var link in LinksIn(line.Text))
                    if (!links.Contains(link))
                        links.Add(link);
            }
        }

        if (pictures.Count == 0 && files.Count == 0 && links.Count == 0)
        {
            content.Add(Empty("아직 사진도 파일도 링크도 없어"));
            return;
        }
        if (pictures.Count > 0)
        {
            content.Add(Heading("사진 " + pictures.Count));
            var tiles = new FxFlowPane(4, 4);
            foreach (var (file, source) in pictures)
                tiles.Children.Add(ThumbOf(file, source));
            content.Add(tiles);
        }
        if (files.Count > 0)
        {
            content.Add(Heading("파일 " + files.Count));
            foreach (var line in files)
                content.Add(FileRow(line));
        }
        if (links.Count > 0)
        {
            content.Add(Heading("링크 " + links.Count));
            foreach (var url in links)
                content.Add(LinkRow(url));
        }
    }

    /// <summary>글 속 링크들. 문장 끝 문장부호는 링크에서 뗀다</summary>
    public static List<string> LinksIn(string? text)
    {
        var found = new List<string>();
        if (text == null)
            return found;
        foreach (Match m in Link().Matches(text))
            found.Add(TrailingPunct().Replace(m.Value, ""));
        return found;
    }

    /// <summary>가운데를 정사각형으로 자른 사진. 누르면 말풍선을 누른 것처럼 크게 뜬다</summary>
    private FrameworkElement ThumbOf(string file, string? source)
    {
        var view = FxImages.View(FxImages.Load(file, (int)(Thumb * 2)), Thumb, Thumb);
        view.Stretch = Stretch.UniformToFill;
        view.Clip = new RectangleGeometry(new Rect(0, 0, Thumb, Thumb), ThumbCorner, ThumbCorner);
        var box = new Border { Child = view, Width = Thumb, Height = Thumb, Cursor = Cursors.Hand, ClipToBounds = true };
        box.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ChatImage.Popup(Window.GetWindow(this), file, source);
            chat.FocusInput();
        };
        return box;
    }

    private static FxLabel FileRow(ChatHistory.Line line)
    {
        var name = ChatFile.NameOf(line);
        var label = new FxLabel("📄 " + name, "chat-side-link") { Cursor = Cursors.Hand, MaxWidth = double.MaxValue };
        FxTooltip.Install(label, name);
        label.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ChatFileView.Open(line.File);
        };
        return label;
    }

    private static FxLabel LinkRow(string url)
    {
        var label = new FxLabel(Regex.Replace(url, "^https?://", ""), "chat-side-link") { Cursor = Cursors.Hand, MaxWidth = double.MaxValue };
        FxTooltip.Install(label, url);
        label.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Browser.Open(url);
        };
        return label;
    }

    // ── 지난 대화 ──

    private void DrawPast()
    {
        var entries = chat.Archive.List();
        if (entries.Count == 0)
        {
            content.Add(Empty("아직 지운 대화가 없어"));
            return;
        }
        foreach (var entry in entries)
        {
            var row = Css.Add(new FxHBox(new FxLabel(ChatArchiveDialog.Summary(entry), "partner-name")) { Alignment = Pos.CenterLeft }, "chat-side-row");
            row.Cursor = Cursors.Hand;
            var e2 = entry;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                chat.OpenArchive(entries, e2);
            };
            content.Add(row);
        }
    }

    private static FxLabel Heading(string text) => new(text, "chat-side-sub");

    private static FxLabel Empty(string text) => new(text, "chat-side-sub") { WrapText = true };
}
