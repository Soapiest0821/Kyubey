using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Chat;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Llm;
using Kyubey.Todo;

namespace Kyubey.Ui;

/// <summary>
/// "settings" / "설정" 창 (Java 판 SettingsDialog.show 그대로).
/// 위젯 UI(색 테마 · 투명도 · 할 일 색) / 캐릭터(파트너 · 디스플레이 · 호감도 · 비밀 쪽지) / 훑을 폴더 세 섹션을 위쪽 알약으로 오간다.
/// 색 테마와 투명도는 고르는 동안 위젯에 바로 비춰본다. 폴더 말고는 칸마다 "기본으로" 가 있다.
/// 위젯이 전체화면이면 탭 대신 세 섹션을 나란히 세 칸으로 편다.
/// </summary>
public static class SettingsDialog
{
    private const double FullWidth = 1400;
    private const double FullHeight = 820;

    private enum TodoMode { Default, Theme, Custom }

    private static string Label(TodoMode m) => m switch { TodoMode.Default => "기본", TodoMode.Theme => "테마", _ => "커스텀" };

    /// <summary>파트너 "없음" 알약에 다는 표</summary>
    private static readonly object NoPartner = new();

    /// <summary>창을 띄우고 닫힐 때까지 기다린다. "저장" 으로 닫았으면 그 설정, 아니면 null</summary>
    public static Settings? Show(FxStage? owner, bool full, Action<Window>? onPhone = null)
    {
        var firstRun = !Settings.Exists;
        var settings = Settings.Load();
        var dialog = new FxStage();

        var heading = new FxLabel(firstRun ? "🌸 처음 설정" : "⚙ 설정", "notice-title");

        // ── 훑을 폴더 ──
        var foldersTitle = new FxLabel("훑을 폴더", "dialog-label");
        var foldersSub = new FxLabel("자주 여는 폴더들이 모여 있는 곳을 골라줘. 그 밑의 폴더는 이름만 쳐도 열 수 있게 돼. "
            + "앱은 시작 메뉴에서 알아서 찾고, 빠진 건 \"new\" 로 넣으면 돼. 바꾸고 저장하면 새로 훑어.", "dialog-path-label") { WrapText = true };

        var list = new FxListView<string>("dialog-alias-list") { Height = 110 };
        list.SetAll(settings.ScanRoots);

        var addFolder = new FxButton("＋ 폴더 추가", "dialog-button");
        addFolder.Click += () =>
        {
            var chooser = new Microsoft.Win32.OpenFolderDialog { Title = "훑을 폴더 고르기" };
            if (chooser.ShowDialog(dialog) == true && !list.Items.Contains(chooser.FolderName))
                list.Items.Add(chooser.FolderName);
        };
        var removeFolder = new FxButton("빼기", "dialog-button");
        removeFolder.Click += () =>
        {
            if (list.Selected is { } picked)
                list.Items.Remove(picked);
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete)
            {
                e.Handled = true;
                removeFolder.Fire();
            }
        };
        var folderButtons = new FxHBox(8, addFolder, removeFolder);

        // ── 캐릭터 디스플레이 ──
        var members = settings.Series.Members;
        var mascotPaths = new Dictionary<ChatProfile, string>();
        foreach (var p in members)
        {
            if (settings.MascotImages.TryGetValue(p.Id, out var path) && path != null)
                mascotPaths[p] = path;
        }
        var fitWidth = members.Where(p => settings.MascotFitWidth.Contains(p.Id)).ToHashSet();

        var mascotHint = new FxLabel("수다 화면 밖에선 파트너(없으면 위에서 고른 캐릭터), 수다 화면에선 지금 얘기하는 상대의 그림이 서. "
            + "그림을 안 고른 상대는 안 띄워.", "dialog-path-label") { WrapText = true };

        var showMascots = new List<Action>();
        var mascotRows = new FxVBox(10);
        foreach (var p in members)
        {
            var preview = FxImages.View(null, 60, 60);
            var frame = new FxStack(preview) { Width = 60, Height = 60 };

            var name = new FxLabel(p.DisplayName, "dialog-label");
            var pathLabel = new FxLabel("", "dialog-path-label") { WrapText = true };
            var pick = new FxButton("고르기…", "dialog-button");
            var clear = new FxButton("빼기", "dialog-button");
            var fit = new FxButton("크기…", "dialog-button");

            void ShowOne()
            {
                mascotPaths.TryGetValue(p, out var file);
                var image = LoadMascot(p, file);
                var wide = WiderThanDefault(image);
                preview.Source = image;
                var where = file ?? "없음 — 안 띄워";
                pathLabel.Text = wide ? where + "\n" + (fitWidth.Contains(p) ? "가로에 맞춤" : "왼쪽으로 넓게") : where;
                clear.IsEnabled = file != null;
                fit.IsEnabled = wide;
            }
            showMascots.Add(ShowOne);
            ShowOne();

            pick.Click += () =>
            {
                var chooser = new Microsoft.Win32.OpenFileDialog
                {
                    Title = p.DisplayName + " 그림 고르기",
                    Filter = "그림|*.png;*.gif;*.jpg;*.jpeg;*.bmp",
                };
                if (mascotPaths.TryGetValue(p, out var current) && Path.GetDirectoryName(current) is { } dir && Directory.Exists(dir))
                    chooser.InitialDirectory = dir;
                if (chooser.ShowDialog(dialog) != true)
                    return;
                mascotPaths[p] = chooser.FileName;
                fitWidth.Remove(p);
                var image = LoadMascot(p, chooser.FileName);
                if (WiderThanDefault(image) && MascotFitDialog.Ask(dialog, image, p.DisplayName, false) == true)
                    fitWidth.Add(p);
                ShowOne();
            };
            fit.Click += () =>
            {
                var picked = MascotFitDialog.Ask(dialog, preview.Source, p.DisplayName, fitWidth.Contains(p));
                if (picked == null)
                    return;
                if (picked.Value)
                    fitWidth.Add(p);
                else
                    fitWidth.Remove(p);
                ShowOne();
            };
            clear.Click += () =>
            {
                mascotPaths.Remove(p);
                fitWidth.Remove(p);
                ShowOne();
            };

            var info = new FxVBox(4, name, pathLabel);
            FxBox.SetGrow(info, true);
            mascotRows.Add(new FxHBox(12, frame, info, pick, fit, clear) { Alignment = Pos.CenterLeft });
        }

        var hideMascot = new FxCheckBox("그림 숨기기 (위젯에서 그림을 오른쪽 클릭해도 숨어)", "dialog-path-label") { IsSelected = settings.MascotHidden };
        var reserveSpace = new FxCheckBox("그림이 없어도 오른쪽 아래 자리 비워두기", "dialog-path-label") { IsSelected = settings.ReserveMascotSpace };

        var mascotTitle = Section("캐릭터 디스플레이", () =>
        {
            mascotPaths.Clear();
            fitWidth.Clear();
            showMascots.ForEach(a => a());
            hideMascot.IsSelected = false;
            reserveSpace.IsSelected = true;
        });
        var mascotRow = new FxVBox(10, mascotHint, mascotRows, hideMascot, reserveSpace);

        // ── 위젯 색 테마 ──
        var originalTheme = settings.WidgetTheme;
        var themeGroup = new FxToggleGroup();
        var themeRow = new FxFlowPane(6, 6);
        foreach (var t in Theme.All)
            themeRow.Children.Add(Toggle(themeGroup, t.Label, t, t == Theme.Of(settings.WidgetTheme)));

        // ── 파트너 ──
        var originalPartner = settings.MainPartner;
        var partnerGroup = new FxToggleGroup();
        var partnerToggles = new FxFlowPane(6, 6);
        partnerToggles.Children.Add(Toggle(partnerGroup, "없음", NoPartner, originalPartner == null));
        foreach (var p in members)
            partnerToggles.Children.Add(Toggle(partnerGroup, p.DisplayName, p, p == originalPartner));

        var originalDisplay = ChatProfile.Of(settings.DisplayCharacter) is { } d && members.Contains(d) ? d : settings.Series.Default;
        var displayGroup = new FxToggleGroup();
        var displayToggles = new FxFlowPane(6, 6);
        foreach (var p in members)
            displayToggles.Children.Add(Toggle(displayGroup, p.DisplayName, p, p == originalDisplay));
        var displayTitle = new FxLabel("세울 캐릭터", "dialog-label");
        var displayHint = new FxLabel("파트너가 없을 때 수다 화면 밖에 설 캐릭터야. 파트너가 있으면 파트너가 서.", "dialog-path-label") { WrapText = true };
        void LockDisplay() => displayToggles.IsEnabled = PickedPartner(partnerGroup) == null;
        partnerGroup.Changed += picked =>
        {
            if (picked?.UserData is ChatProfile p)
                Select(themeGroup, p.Theme);
            LockDisplay();
        };
        LockDisplay();

        var partnerTitle = new FxLabel("파트너", "dialog-label");
        var partnerHint = new FxLabel("먼저 말을 걸고 할 일에 반응하는 건 파트너뿐이야. 딴 상대랑은 수다 화면 위 목록에서 얘기할 수 있어.\n"
            + "⚠ 신중히 골라줘. 한번 정한 파트너를 바꾸거나 끊으면 그 상대 마음이 크게 상할 수 있어.", "dialog-path-label") { WrapText = true };

        var themeTitle = Section("위젯 색 테마", () => Select(themeGroup, (PickedPartner(partnerGroup) ?? settings.Series.Default).Theme));

        // ── 할 일 색 ──
        IReadOnlyList<string> start = settings.TodoFollowTheme ? Theme.Of(settings.WidgetTheme).TodoPalette
            : settings.TodoPalette is not { Count: > 0 } ? TodoColors.DefaultPalette
            : settings.TodoPalette;
        var pickers = new List<FxColorPicker>();
        var pickerRow = new FxHBox(6);
        for (var i = 0; i < TodoColors.DefaultPalette.Count; i++)
        {
            var hex = i < start.Count ? start[i] : TodoColors.DefaultPalette[i];
            var picker = new FxColorPicker(ColorOf(hex)) { Width = 56 };
            pickers.Add(picker);
            pickerRow.Add(picker);
        }

        var startMode = settings.TodoFollowTheme ? TodoMode.Theme
            : start.SequenceEqual(TodoColors.DefaultPalette) ? TodoMode.Default
            : TodoMode.Custom;
        var todoModeGroup = new FxToggleGroup();
        var todoModeRow = new FxHBox(6);
        foreach (var mode in Enum.GetValues<TodoMode>())
            todoModeRow.Add(Toggle(todoModeGroup, Label(mode), mode, mode == startMode));

        void ShowTodo()
        {
            var mode = (TodoMode)todoModeGroup.Selected!.UserData!;
            if (mode == TodoMode.Default)
                ApplyPalette(pickers, TodoColors.DefaultPalette);
            else if (mode == TodoMode.Theme)
                ApplyPalette(pickers, PickedTheme(themeGroup).TodoPalette);
            foreach (var picker in pickers)
            {
                picker.Locked = mode != TodoMode.Custom;
                picker.Focusable = mode == TodoMode.Custom;
            }
        }
        ShowTodo();
        todoModeGroup.Changed += picked =>
        {
            if (picked != null)
                ShowTodo();
        };

        var todoTitle = Section("할 일 색", () => Select(todoModeGroup, TodoMode.Default));

        // ── 위젯 불투명도 ──
        var originalOpacity = settings.WidgetOpacity;
        var opacity = new FxSlider(Settings.MinOpacity, Settings.MaxOpacity, settings.WidgetOpacity)
        {
            TickFrequency = 0.1,
            IsSnapToTickEnabled = true,
            TickPlacement = System.Windows.Controls.Primitives.TickPlacement.BottomRight,
            SmallChange = 0.1,
            LargeChange = 0.1,
        };
        FxBox.SetGrow(opacity, true);
        var opacityValue = new FxLabel("", "dialog-path-label") { MinWidth = 90 };
        void ShowOpacity()
        {
            opacityValue.Text = OpacityText(opacity.Value);
            if (owner != null)
                Preview(owner, PickedTheme(themeGroup), opacity.Value);
        }
        themeGroup.Changed += picked =>
        {
            if (picked == null)
                return;
            ShowTodo();
            ShowOpacity();
        };
        opacity.ValueChanged += (_, e) =>
        {
            if (Math.Abs(e.OldValue - e.NewValue) > 1e-6)
                ShowOpacity();
        };
        opacityValue.Text = OpacityText(opacity.Value);

        var opacityTitle = Section("위젯 불투명도", () => opacity.Value = Settings.DefaultOpacity);
        var opacityHint = new FxLabel("20%가 가장 많이 비치고, 100%는 하나도 안 비쳐. 글씨와 그림은 그대로야.", "dialog-path-label");
        var opacityRow = new FxHBox(10, opacity, opacityValue) { Alignment = Pos.CenterLeft };

        // ── 글꼴 ──
        var usePretendard = new FxCheckBox("Pretendard 쓰기 (끄면 맑은 고딕)", "dialog-path-label") { IsSelected = settings.UsePretendard };
        var fontTitle = Section("글꼴", () => usePretendard.IsSelected = true);

        // ── 단축키로 여는 화면 ──
        var openGroup = new FxToggleGroup();
        var openWidget = new FxRadioButton("기본 위젯", "dialog-path-label") { Group = openGroup };
        var openAurora = new FxRadioButton("오로라 (화면 가운데 빛 속 입력창 — Alt+↑ 로 기본 위젯, 거기서 ↓ 로 오로라)", "dialog-path-label") { Group = openGroup };
        (settings.IsHotkeyAurora ? openAurora : openWidget).IsSelected = true;
        var openRow = new FxVBox(6, openWidget, openAurora);

        var auroraTodos = new FxCheckBox("오로라에 할 일 띄우기 (안 한 건 밑에서, 끝낸 건 위에서 떠다녀)", "dialog-path-label") { IsSelected = settings.AuroraTodos };
        var openTitle = Section("단축키로 여는 화면 (" + Win.GlobalHotkey.OpenName() + ")", () =>
        {
            openWidget.IsSelected = true;
            auroraTodos.IsSelected = true;
        });

        // ── 전체화면 ──
        var startFull = new FxCheckBox("기본 위젯을 열 때 전체화면으로 띄우기 (떠 있는 동안엔 F11 로 오가)", "dialog-path-label") { IsSelected = settings.OpenFullScreen };
        var escFull = new FxCheckBox("전체화면에서 Esc 로 전체화면 풀기 (끄면 Esc 는 나가기 · 숨기기만)", "dialog-path-label") { IsSelected = settings.EscExitsFullScreen };
        var fullTitle = Section("전체화면", () =>
        {
            startFull.IsSelected = false;
            escFull.IsSelected = true;
        });

        // ── 호감도 표시 ──
        var showLiking = new FxCheckBox("수다 화면 위에 호감도 띄우기", "dialog-path-label") { IsSelected = settings.ShowLiking };
        string[] likingRanges = { "300 이상", "0 ~ 299", "-100 ~ -1", "-100 미만" };
        var emojiFields = new List<FxTextField>();
        var emojiRow = new FxFlowPane(12, 6);
        for (var i = 0; i < likingRanges.Length; i++)
        {
            var field = new FxTextField(Affection.EmojiAt(i, settings.LikingEmojis), "dialog-textfield")
            {
                Width = 56,
                PromptText = Affection.DefaultEmojis[i],
            };
            emojiFields.Add(field);
            var range = new FxLabel(likingRanges[i], "dialog-path-label");
            emojiRow.Children.Add(new FxHBox(6, range, field) { Alignment = Pos.CenterLeft });
        }
        var likingTitle = Section("호감도 표시", () =>
        {
            showLiking.IsSelected = true;
            for (var i = 0; i < emojiFields.Count; i++)
                emojiFields[i].Text = Affection.DefaultEmojis[i];
        });

        // ── 호감도 변동 이유 ──
        var reasonGroup = new FxToggleGroup();
        var reasonPartner = new FxRadioButton("파트너만 바로 보이기", "dialog-path-label") { Group = reasonGroup };
        var reasonNow = new FxRadioButton("바로 보이기", "dialog-path-label") { Group = reasonGroup };
        (settings.LikingReasons == Settings.ReasonsNow ? reasonNow : reasonPartner).IsSelected = true;
        string? PickedReasons() => reasonNow.IsSelected ? Settings.ReasonsNow : null;
        var reasonRow = new FxHBox(16, reasonPartner, reasonNow) { Alignment = Pos.CenterLeft };
        var reasonHint = new FxLabel($"파트너만 바로 보이면 딴 상대 이유는 다음 날 아침 {Days.DayStartsAt}시에 열려. 이유는 수다 화면 위 호감도를 두 번 누르면 보여.", "dialog-path-label") { WrapText = true };
        var reasonTitle = Section("호감도 변동 이유", () => reasonPartner.IsSelected = true);

        // ── 비밀 쪽지 ──
        var useNotes = new FxCheckBox("비밀 쪽지 보내기", "dialog-path-label") { IsSelected = settings.SecretNotes };
        var clickGroup = new FxToggleGroup();
        var doubleClick = new FxRadioButton("두 번 눌러 열기", "dialog-path-label") { Group = clickGroup };
        var singleClick = new FxRadioButton("한 번 눌러 열기", "dialog-path-label") { Group = clickGroup };
        (settings.NoteSingleClick ? singleClick : doubleClick).IsSelected = true;
        void LockClicks() => doubleClick.IsEnabled = singleClick.IsEnabled = useNotes.IsSelected;
        useNotes.Changed += _ => LockClicks();
        LockClicks();
        var clickRow = new FxHBox(16, doubleClick, singleClick) { Alignment = Pos.CenterLeft };
        var noteTitle = Section("비밀 쪽지", () =>
        {
            useNotes.IsSelected = true;
            doubleClick.IsSelected = true;
        });

        // ── 말풍선 뜸 ──
        var useTyping = new FxCheckBox("두 번째 말풍선부터 치는 만큼 쉬었다 올리기", "dialog-path-label") { IsSelected = settings.TypingDelay };
        var typingMs = new FxTextField(settings.TypingMsPerByte.ToString(), "dialog-textfield")
        {
            Width = 70,
            PromptText = Settings.DefaultTypingMsPerByte.ToString(),
        };
        var lastTyping = typingMs.Text;
        typingMs.TextChanged += (_, _) =>
        {
            // 숫자만 (다섯 자리까지)
            if (typingMs.Text.Length <= 5 && typingMs.Text.All(char.IsAsciiDigit))
                lastTyping = typingMs.Text;
            else
            {
                var caret = Math.Max(0, typingMs.CaretIndex - 1);
                typingMs.Text = lastTyping;
                typingMs.CaretIndex = Math.Min(caret, lastTyping.Length);
            }
        };
        void LockTyping() => typingMs.IsEnabled = useTyping.IsSelected;
        useTyping.Changed += _ => LockTyping();
        LockTyping();
        var typingUnit = new FxLabel("ms / 바이트 (한글 한 글자는 3바이트)", "dialog-path-label");
        var typingRow = new FxHBox(8, typingMs, typingUnit) { Alignment = Pos.CenterLeft };
        var typingTitle = Section("말풍선 뜸", () =>
        {
            useTyping.IsSelected = true;
            typingMs.Text = Settings.DefaultTypingMsPerByte.ToString();
        });

        // ── 답할 때 생각 ──
        var thinkGroup = new FxToggleGroup();
        var thinkMinimal = new FxRadioButton("거의 안 하기 (minimal)", "dialog-path-label") { Group = thinkGroup };
        var thinkLow = new FxRadioButton("조금 하기 (low)", "dialog-path-label") { Group = thinkGroup };
        (settings.ChatThinking == Settings.ThinkingLow ? thinkLow : thinkMinimal).IsSelected = true;
        var thinkRow = new FxHBox(16, thinkMinimal, thinkLow) { Alignment = Pos.CenterLeft };
        var thinkHint = new FxLabel("거의 안 하면 답이 싸고 빨라. 수다 답에만 먹고, 서류 만들기 · 기억 접기 · 목표 쪼개기는 늘 low 야.", "dialog-path-label") { WrapText = true };
        var thinkTitle = Section("답할 때 생각", () => thinkMinimal.IsSelected = true);

        // ── 저장 / 취소 ──
        var error = new FxLabel("", "dialog-path-label") { Visibility = Visibility.Collapsed };

        Settings? saved = null;
        void Save()
        {
            var partner = PickedPartner(partnerGroup);
            if (partner != originalPartner && !ConfirmPartner(dialog, originalPartner, partner))
                return;
            var palette = pickers.Select(p => FxColorPicker.Hex(p.Value)).ToList();
            var todoMode = (TodoMode)todoModeGroup.Selected!.UserData!;
            settings.ScanRoots = list.Items.ToList();
            // 여기 안 나오는 상대(마마마)의 그림 설정은 그대로 둔다
            var shown = members.Select(p => p.Id).ToHashSet();
            settings.MascotImages = settings.MascotImages.Where(e => !shown.Contains(e.Key))
                .Concat(mascotPaths.Select(e => KeyValuePair.Create(e.Key.Id, e.Value))).ToDictionary(e => e.Key, e => e.Value);
            settings.MascotFitWidth = settings.MascotFitWidth.Where(id => !shown.Contains(id))
                .Concat(members.Where(fitWidth.Contains).Select(p => p.Id)).ToList();
            settings.MascotHidden = hideMascot.IsSelected;
            settings.DisplayCharacter = (displayGroup.Selected?.UserData as ChatProfile)?.Id;
            settings.ReserveMascotSpace = reserveSpace.IsSelected;
            settings.TodoFollowTheme = todoMode == TodoMode.Theme;
            settings.TodoPalette = todoMode != TodoMode.Custom || palette.SequenceEqual(TodoColors.DefaultPalette) ? null : palette;
            settings.WidgetOpacity = Settings.ClampOpacity(opacity.Value);
            settings.WidgetTheme = PickedTheme(themeGroup).Id;
            settings.UsePretendard = usePretendard.IsSelected;
            settings.HotkeyOpens = openAurora.IsSelected ? Settings.HotkeyAurora : Settings.HotkeyWidget;
            settings.AuroraTodos = auroraTodos.IsSelected;
            settings.OpenFullScreen = startFull.IsSelected;
            settings.EscExitsFullScreen = escFull.IsSelected;
            if (partner != originalPartner)
            {
                PartnerBond.ApplyTo(settings, settings.Series, PartnerBond.Change(PartnerBond.Of(settings, settings.Series), partner, Days.NowMs()));
                settings.ChatPartner = null;
            }
            settings.ShowLiking = showLiking.IsSelected;
            settings.LikingReasons = PickedReasons();
            settings.SecretNotes = useNotes.IsSelected;
            settings.NoteSingleClick = singleClick.IsSelected;
            settings.TypingDelay = useTyping.IsSelected;
            settings.ChatThinking = thinkLow.IsSelected ? Settings.ThinkingLow : Settings.ThinkingMinimal;
            settings.TypingMsPerByte = string.IsNullOrWhiteSpace(typingMs.Text) ? Settings.DefaultTypingMsPerByte : int.Parse(typingMs.Text);
            var emojis = emojiFields.Select((f, i) => f.Text.Trim().Length == 0 ? Affection.DefaultEmojis[i] : f.Text.Trim()).ToList();
            settings.LikingEmojis = emojis.SequenceEqual(Affection.DefaultEmojis) ? null : emojis;
            try
            {
                settings.Save();
                saved = settings;
                dialog.Close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error.Text = "설정을 못 썼어: " + ex.Message;
                error.Visibility = Visibility.Visible;
            }
        }

        var cancel = new FxButton(firstRun ? "나중에" : "취소", "dialog-button");
        cancel.Click += dialog.Close;
        var ok = new FxButton("저장", "dialog-button-primary");
        ok.Click += Save;

        // 지금 칸들에 든 값 — 처음과 달라졌으면 Esc 로 닫을 때 저장할지 묻는다
        string Form() => string.Join("\u0001", new object?[]
        {
            string.Join("|", list.Items), string.Join("|", mascotPaths.OrderBy(e => e.Key.Id).Select(e => e.Key.Id + "=" + e.Value)),
            string.Join("|", fitWidth.Select(p => p.Id).OrderBy(x => x)), hideMascot.IsSelected, reserveSpace.IsSelected,
            themeGroup.Selected?.UserData, partnerGroup.Selected?.UserData, displayGroup.Selected?.UserData, todoModeGroup.Selected?.UserData,
            string.Join("|", pickers.Select(p => p.Value)), opacity.Value, usePretendard.IsSelected, openAurora.IsSelected, auroraTodos.IsSelected,
            startFull.IsSelected, escFull.IsSelected, showLiking.IsSelected, string.Join("|", emojiFields.Select(f => f.Text)),
            PickedReasons(), useNotes.IsSelected, singleClick.IsSelected, useTyping.IsSelected, typingMs.Text, thinkLow.IsSelected,
        }.Select(o => o?.GetHashCode().ToString() + ":" + o));
        var originalForm = Form();

        var buttons = new FxHBox(8) { Alignment = Pos.CenterRight };
        if (onPhone != null && !firstRun)
        {
            var phone = new FxButton("📱 폰 연결…", "dialog-button");
            phone.Click += () => onPhone(dialog);
            buttons.Add(phone);
        }
        buttons.Add(FxRegion.Spacer(), cancel, ok);

        var widgetPage = Page(themeTitle, themeRow, opacityTitle, opacityRow, opacityHint, fontTitle, usePretendard,
            openTitle, openRow, auroraTodos, fullTitle, startFull, escFull, todoTitle, todoModeRow, pickerRow);
        var characterPage = Page(partnerTitle, partnerToggles, partnerHint, displayTitle, displayToggles, displayHint,
            mascotTitle, mascotRow, likingTitle, showLiking, emojiRow, reasonTitle, reasonRow, reasonHint, noteTitle, useNotes, clickRow, typingTitle, useTyping, typingRow,
            thinkTitle, thinkRow, thinkHint);
        var folderPage = Page(foldersTitle, foldersSub, list, folderButtons);

        var scroll = new FxScroll(null, "keys-scroll") { FitToWidth = true, Height = 340 };

        var startPage = firstRun ? folderPage : widgetPage;
        var pageGroup = new FxToggleGroup();
        var characterTab = Toggle(pageGroup, "🌸 캐릭터", characterPage, startPage == characterPage);
        var pageRow = new FxHBox(6, Toggle(pageGroup, "🎨 위젯 UI", widgetPage, startPage == widgetPage), characterTab,
            Toggle(pageGroup, "📁 훑을 폴더", folderPage, startPage == folderPage));
        // 캐릭터들은 Gemini 로 말하니까, 키가 없으면 캐릭터 탭은 잠가둔다
        var hasKey = GeminiClient.ReadKeys().Count > 0;
        characterTab.IsEnabled = hasKey;
        var lockedHint = new FxLabel("🔒 캐릭터 탭은 Gemini 키를 등록해야 열려. 기본 화면에 \"keys\" 를 쳐서 등록해줘.", "dialog-path-label")
        {
            WrapText = true,
            Visibility = hasKey ? Visibility.Collapsed : Visibility.Visible,
        };
        if (!full)
            scroll.Content = startPage;
        pageGroup.Changed += picked =>
        {
            if (picked?.UserData is FxVBox page)
            {
                scroll.Content = page;
                scroll.ScrollToTop();
            }
        };

        FxVBox root;
        if (full)
        {
            var characterColumn = Column("🌸 캐릭터", characterPage);
            characterColumn.IsEnabled = hasKey;
            var columns = new FxHBox(18, Column("🎨 위젯 UI", widgetPage), characterColumn, Column("📁 훑을 폴더", folderPage));
            FxBox.SetGrow(columns, true);
            root = new FxVBox(12, heading, lockedHint, columns, error, buttons);
            var screen = SystemParameters.WorkArea;
            root.Width = Math.Min(FullWidth, screen.Width * 0.94);
            root.Height = Math.Min(FullHeight, screen.Height * 0.92);
        }
        else
        {
            root = new FxVBox(12, heading, pageRow, lockedHint, scroll, error, buttons) { Width = 520 };
        }
        Css.Add(root, "dialog-root");
        root.Padding = new Thickness(22);

        dialog.Root = root;
        dialog.OnEscape = () =>
        {
            if (Form() == originalForm)
            {
                dialog.Close();
                return true;
            }
            // 기본은 "저장" — 고친 걸 엔터 한 번에 날리지 않게. Esc 로 닫으면 그냥 계속 고친다
            var picked = Notice.Ask(dialog, "바뀐 설정이 있어. 저장할까?", "저장", "저장 안 함", "계속 고칠래");
            if (picked == 0)
                Save();
            else if (picked == 1)
                dialog.Close();
            return true;
        };
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                Save();
            }
        };
        dialog.ContentRendered += (_, _) => (firstRun ? addFolder : ok).Focus();
        dialog.Closed += (_, _) =>
        {
            if (saved != null)
                return;
            // 처음 뜬 거면 "나중에" 여도 테마만은 남긴다 — 다음에 또 안 뜨게
            if (!Settings.Exists)
            {
                var fresh = new Settings { WidgetTheme = PickedTheme(themeGroup).Id };
                fresh.Save();
                saved = fresh;
                return;
            }
            // 저장 안 하고 닫았으면 비춰보던 테마와 투명도를 되돌린다
            if (owner != null)
                Preview(owner, Theme.Of(originalTheme), originalOpacity);
        };
        dialog.ShowAndWait(owner);
        return saved;
    }

    /// <summary>위젯 창에만 테마 · 투명도를 비춰본다 (Java 판 applyStyle(owner.getScene(), …))</summary>
    private static void Preview(FxStage owner, Theme theme, double opacity) => owner.PreviewSheet(theme, opacity);

    /// <summary>배율을 위젯 바탕의 불투명도로 — 0.4 → "20%", 1.8 → "90%"</summary>
    internal static string OpacityText(double v) => Math.Round(v / Settings.MaxOpacity * 100, MidpointRounding.AwayFromZero) + "%";

    /// <summary>칸 제목 + 오른쪽 끝의 "기본으로"</summary>
    private static FxHBox Section(string title, Action reset)
    {
        var label = new FxLabel(title, "dialog-label");
        var button = new FxButton("기본으로", "dialog-button");
        button.Click += reset;
        return new FxHBox(8, label, FxRegion.Spacer(), button) { Alignment = Pos.CenterLeft };
    }

    /// <summary>전체화면 설정의 한 칸 — 섹션 제목 밑에 그 섹션을 따로 굴린다. 세 칸이 너비를 똑같이 나눈다</summary>
    private static FxVBox Column(string title, FxVBox page)
    {
        var label = new FxLabel(title, "notice-title");
        var scroll = new FxScroll(page, "keys-scroll") { FitToWidth = true };
        FxBox.SetGrow(scroll, true);
        var column = new FxVBox(10, label, scroll);
        // prefWidth(0) + Hgrow — 세 칸이 너비를 똑같이 나눈다
        FxBox.SetBasis(column, 0);
        FxBox.SetGrow(column, true);
        return column;
    }

    private static FxVBox Page(params UIElement[] nodes) => new(12, nodes) { Padding = new Thickness(0, 0, 6, 0) };

    private static Theme PickedTheme(FxToggleGroup group) => group.Selected?.UserData as Theme ?? Theme.Default;

    private static ChatProfile? PickedPartner(FxToggleGroup group) => group.Selected?.UserData as ChatProfile;

    /// <summary>파트너를 고르고 · 바꾸고 · 끊기 전에 한 번 더 묻는다. 그래도 하겠다면 true</summary>
    private static bool ConfirmPartner(Window owner, ChatProfile? before, ChatProfile? after)
    {
        string message;
        if (before == null)
            message = after!.DisplayName + " 을(를) 파트너로 정할까?\n\n"
                + "파트너는 신중히 골라줘. 나중에 바꾸거나 끊으면 " + after.DisplayName + " 마음이 크게 상할 수 있어.";
        else if (after == null)
            message = before.DisplayName + " 이(가) 이제 파트너가 아니게 돼. 정말 끊을까?\n\n"
                + before.DisplayName + " 마음이 크게 상할 수 있어. 신중히 생각해줘.";
        else
            message = "파트너를 " + before.DisplayName + " 에서 " + after.DisplayName + " (으)로 바꿀까?\n\n"
                + before.DisplayName + " 마음이 크게 상할 수 있어. 신중히 골라줘.";
        if (Notice.Ask(owner, message, "다시 생각할래", "그래도 할래") != 1)
            return false;
        if (after == null || PartnerBond.Liking(after) >= 0)
            return true;
        return Notice.Ask(owner, after.DisplayName + " 의 호감도가 " + PartnerBond.Liking(after) + " 이야.\n\n"
            + "지금 사이로는 파트너가 돼도 반기지 않아. 호감도가 오르기는커녕 더 떨어질 거야. 정말 파트너로 정할까?",
            "다시 생각할래", "그래도 정할래") == 1;
    }

    private static void Select(FxToggleGroup group, object data)
    {
        foreach (var toggle in group.Toggles)
        {
            if (Equals(toggle.UserData, data))
                toggle.IsSelected = true;
        }
    }


    /// <summary>하나만 고르는 알약 단추 (LLM 모드 스위치 생김새). 고른 걸 다시 눌러도 꺼지지 않는다</summary>
    private static FxToggleButton Toggle(FxToggleGroup group, string label, object data, bool selected)
    {
        var b = new FxToggleButton(label, "llm-mode") { UserData = data, Group = group, AllowDeselect = false };
        if (selected)
            b.IsSelected = true;
        return b;
    }

    /// <summary>색 묶음을 칸에 채운다. 묶음이 짧으면 처음부터 돌려 쓴다</summary>
    private static void ApplyPalette(List<FxColorPicker> pickers, IReadOnlyList<string> palette)
    {
        for (var i = 0; i < pickers.Count; i++)
            pickers[i].Value = ColorOf(palette[i % palette.Count]);
    }

    private static Color ColorOf(string hex) => CssValues.ColorOf(hex) ?? Colors.Gray;

    /// <summary>이 상대에게 세울 그림 (고른 파일, 없으면 마도카만 기본 그림)</summary>
    public static ImageSource? LoadMascot(ChatProfile profile, string? path) =>
        Settings.MascotImagePath(profile, path) is { } p ? FxImages.Load(p, (int)(Settings.MascotHeight * 2)) : null;

    /// <summary>기본 마도카보다 옆으로 넓은 그림인지</summary>
    public static bool WiderThanDefault(ImageSource? image) =>
        image is System.Windows.Media.Imaging.BitmapSource b && b.PixelHeight > 0 && (double)b.PixelWidth / b.PixelHeight > Settings.MascotRatio + 1e-3;
}
