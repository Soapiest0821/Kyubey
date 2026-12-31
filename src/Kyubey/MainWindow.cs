using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kyubey.Capturing;
using Kyubey.Chat;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Goal;
using Kyubey.Index;
using Kyubey.Llm;
using Kyubey.Notepad;
using Kyubey.Search;
using Kyubey.Share;
using Kyubey.Sync;
using Kyubey.Todo;
using Kyubey.Ui;
using Kyubey.Win;

namespace Kyubey;

/// <summary>
/// 위젯 창 (Java 판 Main). 화면을 통째로 갈아끼우는 자리(root) 하나에 한 줄 검색 / 목표 쪼개기(←) / 수다(→) / 메모장(↓) 이 번갈아 선다.
///
/// 입력할 때마다 결과를 다시 찾고, ↑↓ 로 고르고 Enter · 클릭으로 연다. 빈 입력창에서 ↑ 는 최근 기록.
/// Esc 는 끄지 않고 숨긴다 (다시 부르는 건 Win+Alt+Space, hotkey.txt 로 바꿀 수 있다). 단축키를 못 걸었으면 숨겼다간 못 부르니 끈다.
/// 오른쪽 아래엔 상대 그림이 서고, 그 옆에 안 읽은 말 · 쪼개 둔 목표 배지가 뜬다.
/// F11 · 크게 펴기는 전체화면, 단축키로 여는 화면을 오로라로 고르면 화면 가운데 빛 속에 입력창만 뜬다.
/// </summary>
public sealed class MainWindow : FxStage
{
    private const string WidgetTitle = AppInfo.WindowTitle;
    private const string PromptText = "여기에 입력하세요";
    private const int HistoryLimit = 8;
    private const int TopLimit = 10;
    private const double ListHeight = 200;
    private const double HistoryRow = 46;
    private const double TopPad = 100;
    private const double MascotMargin = 12;
    private const double ChatSideGap = 8;
    private const double TodoWidth = 280;
    private const double TodoHeight = 225;
    private const double TodoInset = 24;
    private const double BadgeGap = 8;
    private const double InputWidth = 350;
    private const double FullInputWidth = 520;
    private const double GlowPad = 120;
    private const double WindowWidth = 600;
    private const double WindowHeight = 400;
    private const double BadgeRise = 0.66;

    private static double MascotHeight => Settings.MascotHeight;
    private static double EmptyMascotWidth => Settings.MascotWidth;

    private readonly Launcher launcher;
    private readonly History history;
    private readonly ILlmClient llm;
    private readonly BasePrompt basePrompt = new(BasePrompt.DefaultPath);
    private readonly PhoneSync phoneSync = new(Paths.JsonDir, PhoneSync.DefaultDir);

    private readonly FxTextField inputField = new();
    private readonly FxListView<SearchResult> resultList = new();
    private readonly FxPopup historyPopup;
    private bool historyUp;
    /// <summary>PlaceList 가 판을 내리는 중 — 그 닫힘은 사람이 접은 게 아니다</summary>
    private bool placing;
    private readonly GoalPane goalPane;
    private readonly NotepadPane notepadPane;
    private ChatPane chatPane;
    private readonly TodoPane todoPane;
    private readonly FxHBox todoRow;
    private readonly PartnerFloat partnerFloat;
    private readonly WinNotify notify;

    private double chatReserve = -1;
    private double chatBelow;

    private readonly FxBorderPane root = new();
    private readonly FxVBox topBox;
    private FrameworkElement? focusTarget;
    private readonly Grid layers = new();
    private readonly FxLabel unreadBadge = new("", "unread-badge");
    private readonly FxLabel goalBadge = new("💬 !", "unread-badge");
    private readonly FxHBox badges;
    private string[]? splitAt;
    private readonly Image mascotView = new() { Height = Settings.MascotHeight, Stretch = Stretch.Uniform, Cursor = Cursors.Hand };
    private readonly TranslateTransform mascotShift = new();
    private int unread;
    private bool mascotHidden;
    private bool mascotCovered;
    private bool reserveEmptyMascot;

    private GlobalHotkey? hotkeys;
    private bool hotkeyReady;
    private bool fullMode;
    private bool syncing;
    private bool aurora;
    private bool backToAurora;
    private bool auroraOn;
    private readonly FxStack auroraBox = new();
    private readonly AuroraTodos auroraTodos;
    private readonly FxStage auroraWindow;
    private bool mascotFloating;
    /// <summary>화면을 덮고 있는지 (전체화면 · 오로라). 덮기 전 창 자리를 들고 있다</summary>
    private bool covering;
    private Point normalAt;

    public MainWindow()
    {
        Widget = true;
        ApplySheet();
        Title = WidgetTitle;
        ShowInTaskbar = true;
        SizeToContent = SizeToContent.Manual;
        Width = WindowWidth;
        Height = WindowHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.None);
        KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.None);
        if (WinNotify.IconPath() is { } ico)
        {
            try
            {
                Icon = BitmapFrame.Create(new Uri(ico));
            }
            catch (Exception)
            {
            }
        }

        // 상대 파일이 아직 예전 자리에 있으면 지금 자리로
        ChatProfile.MoveOldFiles();

        launcher = new Launcher();
        history = new History(Paths.Json("history.json"));
        history.SeedFrom(launcher.Frequency);
        llm = new GeminiClient();

        // ── 입력창 · 결과 목록 ──
        inputField.PromptText = PromptText;
        inputField.Width = InputWidth;
        inputField.Height = 45;
        Css.SetInline(inputField, "-fx-font-size: 16px; -fx-background-color: rgba(255, 255, 255, 0.85); -fx-background-radius: 14; "
            + "-fx-border-radius: 14; -fx-border-color: rgba(255, 255, 255, 0.6); -fx-border-width: 2; -fx-padding: 0 12 0 12;");
        inputField.VerticalContentAlignment = VerticalAlignment.Center;

        resultList.Height = ListHeight;
        resultList.Width = InputWidth;
        resultList.Visibility = Visibility.Collapsed;
        resultList.Focusable = false;
        resultList.CellFactory = (cell, item) =>
        {
            cell.Text = item.Display;
            cell.MouseEnter += (_, _) => resultList.SelectedItem = item;
            cell.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                Activate(item);
                FocusLater(inputField);
            };
        };
        historyPopup = new FxPopup(new Border(), true);
        historyPopup.Hidden += () =>
        {
            if (historyUp && !placing)
                HideResults();
        };

        inputField.TextChanged += (_, _) => OnTextChanged();
        inputField.PreviewKeyDown += OnInputKey;

        // ── 오늘 할 일 ──
        todoPane = new TodoPane { Width = TodoWidth, Height = TodoHeight };
        todoPane.SetColors(Settings.Load().TodoColors);
        todoRow = new FxHBox(todoPane) { Padding = new Thickness(TodoInset, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        todoPane.OnRelease = () => Dispatcher.BeginInvoke(() =>
        {
            if (focusTarget == inputField && !inputField.IsKeyboardFocused && !InTodoField(Keyboard.FocusedElement as DependencyObject))
                FocusNow(inputField);
        }, DispatcherPriority.Input);
        todoPane.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (focusTarget != inputField || InTodoField(e.OriginalSource as DependencyObject))
                return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!inputField.IsKeyboardFocused)
                    FocusNow(inputField);
            }, DispatcherPriority.Input);
        };
        todoPane.OnOpen = () =>
        {
            TodoDialog.Show(Front, todoPane, fullMode);
            todoPane.Refresh();
        };
        todoPane.OnDone = (todo, milestone) => chatPane!.PraiseTodo(TodoText(todo) + milestone switch
        {
            TodoPane.Milestone.Half => " — 이걸로 오늘 할 일을 절반 끝냈어",
            TodoPane.Milestone.All => " — 이걸로 오늘 할 일을 다 끝냈어",
            _ => " — 오늘 할 일을 다 끝내고 더 적어서 끝낸 거야",
        });
        todoPane.OnGoal = (goalId, nodeId) =>
        {
            ShowGoals("");
            if (root.Center == goalPane)
                goalPane!.Reveal(goalId, nodeId);
        };
        todoPane.OnGoalDone = (goalId, nodeId, done) => goalPane!.MarkDone(goalId, nodeId, done);
        todoPane.OnGoalRemove = (goalId, nodeId) => goalPane!.DropTodo(goalId, nodeId);
        todoPane.OnLiking = ShiftLiking;
        todoPane.OnPostpone = todo => chatPane!.ScoldPostpone(TodoText(todo));

        topBox = new FxVBox(10, inputField, resultList, todoRow) { Alignment = Pos.TopCenter, Padding = new Thickness(0, TopPad, 0, 0) };

        auroraTodos = new AuroraTodos(todoPane);
        auroraTodos.SetInput(inputField);
        Css.Add(auroraBox, "full-glow");
        auroraBox.HorizontalAlignment = HorizontalAlignment.Center;
        auroraBox.VerticalAlignment = VerticalAlignment.Center;
        auroraWindow = BuildAuroraWindow();

        Css.Add(root, "widget-root");
        root.Top = topBox;

        // ── 화면들 ──
        goalPane = new GoalPane(llm, new GoalStore(GoalStore.DefaultPath), ShowHome, () => todoPane.Refresh());
        goalPane.TodoSync = todoPane.FinishGoal;
        notepadPane = new NotepadPane(new NotepadStore(NotepadStore.DefaultPath), ShowHome);
        goalPane.OnExpand = Expand;
        notepadPane.OnExpand = Expand;
        goalPane.OnEscFull = EscFull;
        notepadPane.OnEscFull = EscFull;
        notify = new WinNotify(WidgetTitle, () =>
        {
            ShowChat();
            Reveal();
        });
        goalPane.OnSplit = (goalId, nodeId, title, message) =>
        {
            var looking = Shown && Focused && Front.WindowState != WindowState.Minimized;
            if (looking && root.Center == goalPane && goalPane.Showing(goalId))
                return;
            ShowSplit(new[] { goalId, nodeId });
            if (!looking)
                notify.Show(title, message, () =>
                {
                    OpenSplit();
                    Reveal();
                });
        };
        chatPane = BuildChat(Settings.Load());
        var fileClock = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        fileClock.Tick += (_, _) =>
        {
            todoPane.SettleMissed();
            CheckTodoFiles();
        };
        fileClock.Start();
        ChatAvatar.RefreshAll(() => chatPane.RefreshMembers());
        phoneSync.OnChanged = TakePhoneRecords;
        phoneSync.Resume();

        // ── 겹 (화면 · 그림 · 배지 · 상대 목록) ──
        layers.Children.Add(root);
        mascotView.HorizontalAlignment = HorizontalAlignment.Right;
        mascotView.VerticalAlignment = VerticalAlignment.Bottom;
        mascotView.Margin = new Thickness(0, 0, MascotMargin, MascotMargin);
        mascotView.RenderTransform = mascotShift;
        RenderOptions.SetBitmapScalingMode(mascotView, BitmapScalingMode.HighQuality);
        HookMascot();
        layers.Children.Add(mascotView);

        unreadBadge.Visibility = Visibility.Collapsed;
        unreadBadge.Cursor = Cursors.Hand;
        unreadBadge.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowChat();
        };
        goalBadge.Visibility = Visibility.Collapsed;
        goalBadge.Cursor = Cursors.Hand;
        goalBadge.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenSplit();
        };
        badges = new FxHBox(BadgeGap, goalBadge, unreadBadge) { Alignment = Pos.BottomRight, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        badges.Background = null;
        layers.Children.Add(badges);

        partnerFloat = new PartnerFloat(picked =>
        {
            Settings.SaveChatPartner(picked.Id);
            SwitchChat();
        }) { Visibility = Visibility.Collapsed };
        layers.Children.Add(partnerFloat);
        Content = layers;

        reserveEmptyMascot = Settings.Load().ReserveMascotSpace;
        LoadMascot(false);
        mascotView.SizeChanged += (_, _) => PlaceBeside();
        mascotHidden = Settings.Load().MascotHidden;
        HideMascot(mascotHidden);
        root.CenterChanged += (was, now) =>
        {
            if (was == chatPane || now == chatPane)
                RefreshMascot();
        };

        // ── 키 (창 전체) ──
        PreviewKeyDown += OnWindowKey;
        // Esc 안전망 — 화면들이 먼저 받고, 아무도 안 받았을 때만 (FxStage 가 거품 끝에서 부른다)
        OnEscape = HandleEscape;

        // 타이틀바가 없으니 빈 데 아무 데나 잡고 끈다. 덮고 있으면 창 대신 판을 잠깐 옮긴다
        WindowDrag.MakeDraggable(this, root, () => root, () => covering);
        root.PreviewMouseLeftButtonDown += (_, _) => historyPopup.Hide();

        // Win+화살표로 최대화되면 투명 창이 엉망이 되니 되돌린다. 덮지 않을 땐 창 크기도 제자리로
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;
        };
        SizeChanged += (_, _) =>
        {
            if (covering || !IsVisible)
                return;
            if (Math.Abs(Width - WindowWidth) > 1 || Math.Abs(Height - WindowHeight) > 1)
            {
                Width = WindowWidth;
                Height = WindowHeight;
            }
        };

        Activated += (_, _) => OnActivated();
        Deactivated += (_, _) => OnDeactivated();
        SourceInitialized += (_, _) =>
        {
            RegisterHotkeys();
            // 오로라로 시작하면 위젯 창은 오로라 창과 맞바꿀 때까지 감춰 둔다 (잠깐 비치지 않게)
            if (Settings.Load().IsHotkeyAurora)
                Native.Cloak(new WindowInteropHelper(this).Handle, true);
        };
        Loaded += (_, _) =>
        {
            var look = Settings.Load();
            if (look.IsHotkeyAurora)
            {
                aurora = true;
                ApplyFull();
            }
            else if (look.OpenFullScreen && !fullMode)
            {
                SetFullMode(true);
            }
            focusTarget = inputField;
            BringToFront();
            if (!Settings.Exists)
                Dispatcher.BeginInvoke(OpenSettings, DispatcherPriority.ApplicationIdle);
        };
        Closed += (_, _) =>
        {
            closingAll = true;
            auroraWindow.Close();
            hotkeys?.Dispose();
            notify.Dispose();
        };
        PlaceBeside();
    }

    private bool HandleEscape()
    {
        if (EscFull())
            return true;
        if (root.Center == notepadPane)
            notepadPane.Exit();
        else if (root.Center == chatPane || root.Center == goalPane)
            ShowHome();
        else
            Escape();
        return true;
    }

    private static string TodoText(TodoStore.Todo todo) =>
        todo.Content + " (" + todo.Category + (todo.Overdue && todo.Behind ? ", " + todo.OverdueSince + "부터 밀려 있던 것" : "")
        + (todo.DueAt > 0 ? ", 마감 " + TodoDue.Text(todo.DueAt, DateTime.Now) : "") + ")";

    /// <summary>유우카가 할 일을 고칠 때 알아야 할 것</summary>
    private static string TodoNote(TodoStore.Todo todo) =>
        (todo.GoalId != null ? " — 목표에서 온 거라 빼기는 안 됨" : "")
        + (todo.FromYuuka ? " — 네가 적어 준 일" + (todo.DueAt == 0 ? "" : $", 호감도 +{TodoDue.Gain(todo)}/-{TodoDue.Loss(todo)}")
            + (todo.DueAt > 0 && todo.Behind ? ", 마감을 넘겨서 마감은 못 바꿈" : "") : "");

    /// <summary>할 일 마감 때문에 who 의 호감도를 움직인다. 지금 얘기하는 상대가 아니면 파일만 고친다</summary>
    private void ShiftLiking(ChatProfile who, int delta, TodoStore.Todo todo, bool undone)
    {
        var inner = DueInner.Of(todo.Content, delta, undone);
        if (chatPane.Profile == who)
        {
            chatPane.Mind.ShiftLiking(delta, inner);
            return;
        }
        var affection = new Affection(who.PathOf("affection.json"));
        affection.ChangeTo(affection.Load() + delta, delta, inner);
    }

    private bool checkingFiles;

    /// <summary>할 일에 걸어둔 파일의 저장이 멎었으면 유우카가 다 했는지 묻는다 (1분마다, 한 번에 하나). 유우카랑 얘기할 때만</summary>
    private async void CheckTodoFiles()
    {
        if (checkingFiles || !chatPane.Profile.KeepsTodos)
            return;
        var watched = todoPane.Watched().Select(t => (t.Id, t.Content, File: t.WatchFile!, t.WatchSeen, t.WatchAsked)).ToList();
        if (watched.Count == 0)
            return;
        checkingFiles = true;
        try
        {
            // 네트워크 드라이브면 오래 걸릴 수 있어서 화면 스레드 밖에서 본다
            var times = await Task.Run(() => watched.Select(t => TodoPane.WrittenAt(t.File)).ToList());
            for (var i = 0; i < watched.Count; i++)
            {
                var todo = watched[i];
                if (!ChatTodo.Ripe(times[i], todo.WatchSeen, todo.WatchAsked, Days.NowMs()))
                    continue;
                if (chatPane.AskFileDone(todo.Id, todo.Content))
                    todoPane.Asked(todo.Id, times[i]);
                return;
            }
        }
        finally
        {
            checkingFiles = false;
        }
    }

    // ── 창 포커스 ──

    private void OnActivated()
    {
        // 두 창을 맞바꾸느라 옮겨 온 포커스면 새로 들어온 게 아니다
        if (swapping && swapFromActive)
            return;
        todoPane.Refresh();
        todoPane.SettleMissed();
        var overdue = todoPane.Overdue().Select(t => t.Content + " (" + t.Category + ", " + t.OverdueSince + "부터)").ToList();
        chatPane.RemindTodos(todoPane.Day, overdue);
        chatPane.WidgetFocused(true);
    }

    private void OnDeactivated()
    {
        if (swapping)
            return;
        chatPane.WidgetFocused(false);
        if (historyUp)
            HideResults();
        if (!auroraOn || !hotkeyReady)
            return;
        // 빛 밖 클릭은 뒤 창으로 빠지니, 그 창으로 포커스가 넘어가면 닫는다. 우리 창으로 옮겨간 거면 그대로 둔다
        Dispatcher.BeginInvoke(() =>
        {
            if (!auroraOn || swapping || !auroraWindow.IsVisible || auroraWindow.IsActive)
                return;
            if (Application.Current.Windows.Cast<Window>().Any(w => w.IsActive))
                return;
            HideWidget();
        }, DispatcherPriority.Background);
    }

    // ── 그림 · 배지 ──

    private void HookMascot()
    {
        Point press = default;
        Vector start = default;
        var moved = false;
        var down = false;
        mascotView.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            down = true;
            moved = false;
            press = e.GetPosition(layers);
            start = new Vector(mascotShift.X, mascotShift.Y);
            if (mascotFloating)
                mascotView.CaptureMouse();
        };
        mascotView.MouseMove += (_, e) =>
        {
            if (!down || !mascotFloating || e.LeftButton != MouseButtonState.Pressed)
                return;
            var now = e.GetPosition(layers);
            var dx = now.X - press.X;
            var dy = now.Y - press.Y;
            if (Math.Abs(dx) + Math.Abs(dy) > 3)
                moved = true;
            // 판 밖으로는 안 나가게
            var w = mascotView.ActualWidth;
            var h = mascotView.ActualHeight;
            var left = layers.ActualWidth - w - MascotMargin;
            var top = layers.ActualHeight - h - MascotMargin;
            mascotShift.X = Math.Clamp(start.X + dx, -left, MascotMargin);
            mascotShift.Y = Math.Clamp(start.Y + dy, -top, MascotMargin);
        };
        mascotView.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            mascotView.ReleaseMouseCapture();
            var click = down && !moved;
            down = false;
            if (click && root.Center != chatPane)
                ShowChat();
        };
        // 오른쪽 클릭은 치워두기. 도로 세우는 건 "설정" 에서
        mascotView.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            HideMascot(true);
            var settings = Settings.Load();
            settings.MascotHidden = true;
            settings.Save();
        };
    }

    private void LoadMascot(bool inChat)
    {
        var settings = Settings.Load();
        var path = settings.MascotImagePath(inChat);
        mascotView.Source = path != null ? FxImages.Load(path, (int)(Settings.MascotHeight * 2)) : null;
        mascotView.MaxWidth = settings.MascotFitsWidth(inChat) ? Settings.MascotWidth : double.PositiveInfinity;
    }

    /// <summary>
    /// 그림을 재서 옆자리를 잡는다. 수다 화면에는 그림이 선 세로줄을 비우라고, 목표 · 메모장에는 그 위쪽을 쓰라고 알려주고,
    /// 배지는 그 세로줄 바로 왼쪽 — 그림 발밑에서 BadgeRise 만큼 올라간 높이 — 에 세운다
    /// </summary>
    private void PlaceBeside()
    {
        var has = mascotView.Source != null;
        var width = has ? mascotView.ActualWidth : reserveEmptyMascot ? EmptyMascotWidth : 0;
        var height = has ? mascotView.ActualHeight : reserveEmptyMascot ? MascotHeight : 0;
        if (has && width <= 0 && mascotView.Source is BitmapSource b && b.PixelHeight > 0)
        {
            width = Math.Min(mascotView.MaxWidth, MascotHeight * b.PixelWidth / b.PixelHeight);
            height = MascotHeight;
        }
        var reserve = Math.Min(width, EmptyMascotWidth);
        chatReserve = Math.Max(reserve, ChatPane.SideMinWidth) + MascotMargin;
        chatBelow = (mascotHidden ? 0 : height) + MascotMargin + ChatSideGap;
        ReserveChat(chatPane, mascotFloating);
        if (mascotFloating)
            chatPane.SetChatWidth(FullChatWidth());
        goalPane.ReserveRight(reserve, height, MascotMargin);
        notepadPane.ReserveRight(reserve, height, MascotMargin);
        badges.Margin = new Thickness(0, 0, width + MascotMargin + BadgeGap, MascotMargin + height * BadgeRise);
    }

    private void ReserveChat(ChatPane pane, bool floating)
    {
        if (floating)
            pane.ReserveRight(0, 0, 0);
        else
            pane.ReserveRight(chatReserve, MascotMargin, chatBelow);
    }

    private void ShowSplit(string[]? at)
    {
        splitAt = at;
        goalBadge.Visibility = at != null && !mascotHidden && !mascotCovered ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenSplit()
    {
        var at = splitAt;
        if (at == null)
            return;
        ShowGoals("");
        if (root.Center == goalPane)
        {
            goalPane.Reveal(at[0], at[1]);
            ShowSplit(null);
        }
    }

    /// <summary>안 읽은 말 수를 그림 옆에 띄운다. 하나일 땐 숫자를 안 붙인다</summary>
    private void ShowUnread(int count)
    {
        unread = count;
        unreadBadge.Text = count > 1 ? "💬 " + count : "💬";
        unreadBadge.Visibility = count > 0 && !mascotHidden && !mascotCovered ? Visibility.Visible : Visibility.Collapsed;
        if (partnerFloat.Visibility == Visibility.Visible)
            partnerFloat.Refresh(chatPane);
    }

    private void HideMascot(bool hide)
    {
        mascotHidden = hide;
        mascotView.Visibility = !hide && !mascotCovered && mascotView.Source != null ? Visibility.Visible : Visibility.Collapsed;
        unreadBadge.Visibility = !hide && !mascotCovered && unread > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowSplit(splitAt);
        PlaceBeside();
    }

    private void RefreshMascot()
    {
        var settings = Settings.Load();
        reserveEmptyMascot = settings.ReserveMascotSpace;
        LoadMascot(root.Center == chatPane);
        PlaceBeside();
        HideMascot(settings.MascotHidden);
    }

    // ── 전체화면 · 오로라 ──

    private void Expand(bool on)
    {
        if (!syncing)
            SetFullMode(on);
    }

    /// <summary>전체화면에서 Esc — 설정이 켜져 있으면 나가기 · 숨기기 전에 전체화면부터 푼다. 풀었으면 true</summary>
    private bool EscFull()
    {
        if (!fullMode || !Settings.Load().EscExitsFullScreen)
            return false;
        SetFullMode(false);
        return true;
    }

    private void SetFullMode(bool on)
    {
        fullMode = on;
        ApplyFull();
    }

    /// <summary>한 줄 검색 화면(기본 위젯이든 오로라든)에 있는지 — 딴 화면은 root 가운데에 선다</summary>
    private bool AtHome => root.Center == null;

    private void LeaveAurora()
    {
        aurora = false;
        fullMode = Settings.Load().OpenFullScreen;
        ApplyFull();
        FocusLater(inputField);
    }

    private void ShowAurora()
    {
        aurora = true;
        fullMode = false;
        ShowHome();
    }

    /// <summary>지금 화면을 fullMode · aurora 에 맞춰 세운다. 화면을 갈아끼울 때마다도 부른다</summary>
    private void ApplyFull()
    {
        var screen = root.Center;
        if (!AtHome && aurora)
        {
            aurora = false;
            backToAurora = true;
            fullMode = Settings.Load().OpenFullScreen;
        }
        syncing = true;
        goalPane.SetExpanded(fullMode && screen == goalPane);
        notepadPane.SetExpanded(fullMode && screen == notepadPane);
        syncing = false;

        var home = aurora;
        auroraOn = home;
        ResetDrag();
        // 입력창 줄(topBox)은 오로라면 오로라 창의 빛 판으로, 아니면 위젯 창 맨 위로
        var inAurora = topBox.Parent == auroraBox.Grid;
        if (AtHome && home && !inAurora)
        {
            root.Top = null;
            if (!auroraBox.Children.Contains(auroraTodos))
                auroraBox.Children.Add(auroraTodos);
            auroraBox.Children.Add(topBox);
        }
        else if (AtHome && !home && inAurora)
        {
            auroraBox.Children.Remove(topBox);
            root.Top = topBox;
        }
        auroraTodos.Visibility = home && Settings.Load().AuroraTodos ? Visibility.Visible : Visibility.Collapsed;
        var width = home ? FullInputWidth : InputWidth;
        inputField.Width = width;
        resultList.Width = width;
        if (historyUp)
            HideResults();
        else
            PlaceList(false);
        topBox.HorizontalAlignment = home ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        topBox.VerticalAlignment = home ? VerticalAlignment.Center : VerticalAlignment.Top;
        SyncTodoRow();

        var chat = fullMode && screen == chatPane;
        partnerFloat.Visibility = chat ? Visibility.Visible : Visibility.Collapsed;
        partnerFloat.ResetPosition();
        if (chat)
            partnerFloat.Refresh(chatPane);
        mascotFloating = chat;
        chatPane.SetChatWidth(chat ? FullChatWidth() : double.PositiveInfinity);
        chatPane.HorizontalAlignment = HorizontalAlignment.Stretch;
        ReserveChat(chatPane, chat);
        if (!chat)
        {
            mascotShift.X = 0;
            mascotShift.Y = 0;
        }

        mascotCovered = home || (fullMode && !chat && !AtHome);
        HideMascot(mascotHidden);
        Cover(fullMode);
        if (Shown)
            Present(Front);
    }

    /// <summary>창이 지금 모니터를 통째로 덮거나, 원래 크기 · 자리로 돌아간다</summary>
    private void Cover(bool on)
    {
        if (!IsLoaded || covering == on)
            return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var target = PresentationSource.FromVisual(this)?.CompositionTarget;
        var from = target?.TransformFromDevice ?? Matrix.Identity;
        var to = target?.TransformToDevice ?? Matrix.Identity;
        if (on)
        {
            normalAt = new Point(Left, Top);
            var bounds = System.Windows.Forms.Screen.FromHandle(hwnd).Bounds;
            covering = true;
            MoveTo(new Rect(from.Transform(new Point(bounds.Left, bounds.Top)), from.Transform(new Point(bounds.Width, bounds.Height))));
        }
        else
        {
            covering = false;
            MoveTo(new Rect(normalAt, new Size(WindowWidth, WindowHeight)));
        }

        // Left · Top · Width · Height 를 하나씩 바꾸면 창이 모니터 왼쪽 위로 먼저 튀었다가 커진다 — 한 번에 옮긴다.
        // 투명 창이라 새 크기로 다시 그려질 때까지 옛 모습 조각이 남으니, 그동안은 감춰 둔다
        void MoveTo(Rect r)
        {
            var shown = IsVisible;
            if (shown)
                Native.Cloak(hwnd, true);
            var at = to.Transform(r.TopLeft);
            var size = to.Transform(new Point(r.Width, r.Height));
            Native.SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(at.X), (int)Math.Round(at.Y),
                (int)Math.Round(size.X), (int)Math.Round(size.Y), Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            Left = r.Left;
            Top = r.Top;
            Width = r.Width;
            Height = r.Height;
            if (shown)
                UncloakWhenDrawn(hwnd);
        }
    }

    private int cloakTicket;

    /// <summary>옮긴 뒤 새 모습이 그려지면 다시 보인다. 연달아 옮기면 마지막 것만 푼다</summary>
    private void UncloakWhenDrawn(IntPtr hwnd)
    {
        var ticket = ++cloakTicket;
        AfterDrawn(() =>
        {
            if (ticket != cloakTicket)
                return;
            Native.Cloak(hwnd, false);
        });
    }

    /// <summary>
    /// 지금 바꾼 모습이 화면에 그려진 뒤에 부른다. 창을 띄우거나 옮긴 직후엔 밀린 Rendering 이 몰려 오는데
    /// (그림은 아직 옛 모습), 그런 건 빼고 제 박자로 온 프레임을 두 번 센다. 0.5초가 지나도 못 셌으면 그냥 부른다
    /// </summary>
    private static void AfterDrawn(Action then)
    {
        var frames = 0;
        var since = Stopwatch.StartNew();
        var last = TimeSpan.Zero;
        EventHandler? tick = null;
        tick = (_, _) =>
        {
            var now = since.Elapsed;
            var bunched = now - last < TimeSpan.FromMilliseconds(5);
            last = now;
            var late = now >= TimeSpan.FromMilliseconds(500);
            if (!late && (bunched || ++frames < 2))
                return;
            CompositionTarget.Rendering -= tick;
            then();
        };
        CompositionTarget.Rendering += tick;
    }

    // ── 오로라 창 ──

    /// <summary>지금 앞에 서야 할 창 — 오로라면 오로라 창, 아니면 위젯 창. 대화 상자도 이 창 위에 띄운다</summary>
    private FxStage Front => auroraOn ? auroraWindow : this;

    /// <summary>위젯이 (어느 창으로든) 떠 있는지</summary>
    private bool Shown => IsVisible || auroraWindow.IsVisible;

    /// <summary>위젯의 (어느 창이든) 포커스를 쥐고 있는지</summary>
    private bool Focused => IsActive || auroraWindow.IsActive;

    private int swapTicket;
    /// <summary>두 창을 맞바꾸는 중 — 그 사이 오가는 포커스는 사람이 옮긴 게 아니다</summary>
    private bool swapping;
    private bool swapFromActive;

    /// <summary>
    /// target 을 앞에 세운다. 안 떠 있으면 감춘 채 띄우고, 새 모습이 그려진 뒤에야 보이게 하면서 딴 창을 내린다.
    /// 창 크기를 바꾸지 않고 창을 맞바꾸니 빈 화면 · 옛 모습 조각 없이 한 번에 바뀐다
    /// </summary>
    private void Present(FxStage target)
    {
        var other = target == auroraWindow ? (FxStage)this : auroraWindow;
        if (target.IsVisible && !other.IsVisible)
        {
            swapping = false;
            return;
        }
        var hwnd = new WindowInteropHelper(target).EnsureHandle();
        var otherHwnd = new WindowInteropHelper(other).EnsureHandle();
        var ticket = ++swapTicket;
        swapFromActive = Focused;
        swapping = true;
        if (!target.IsVisible)
        {
            if (target == auroraWindow)
                FitAurora();
            Native.Cloak(hwnd, true);
            target.Show();
        }
        AfterDrawn(() =>
        {
            if (ticket != swapTicket)
                return;
            Native.Cloak(hwnd, false);
            if (other.IsVisible)
                other.Hide();
            Native.Cloak(otherHwnd, false);
            swapping = false;
            BringToFront();
        });
    }

    /// <summary>오로라 창을 위젯 창이 있는 모니터에 꼭 맞춘다 (안 보일 때만 부른다)</summary>
    private void FitAurora()
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var bounds = System.Windows.Forms.Screen.FromHandle(hwnd).Bounds;
        var from = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var at = from.Transform(new Point(bounds.Left, bounds.Top));
        var size = from.Transform(new Point(bounds.Width, bounds.Height));
        auroraWindow.Left = at.X;
        auroraWindow.Top = at.Y;
        auroraWindow.Width = size.X;
        auroraWindow.Height = size.Y;
    }

    /// <summary>오로라 창 — 화면을 덮는 투명 창 가운데 빛 판(auroraBox) 하나. 키 · 포커스는 위젯 창과 같이 다룬다</summary>
    private FxStage BuildAuroraWindow()
    {
        var window = new FxStage
        {
            Widget = true,
            Title = WidgetTitle,
            Icon = Icon,
            ShowInTaskbar = true,
            SizeToContent = SizeToContent.Manual,
            WindowStartupLocation = WindowStartupLocation.Manual,
        };
        window.ApplySheet();
        KeyboardNavigation.SetTabNavigation(window, KeyboardNavigationMode.None);
        KeyboardNavigation.SetControlTabNavigation(window, KeyboardNavigationMode.None);
        var layer = new Grid { Background = Brushes.Transparent };
        layer.Children.Add(auroraBox);
        window.Content = layer;
        window.PreviewKeyDown += OnWindowKey;
        window.OnEscape = HandleEscape;
        window.Activated += (_, _) => OnActivated();
        window.Deactivated += (_, _) => OnDeactivated();
        // 빛 밖은 투명해 클릭이 뒤 창으로 빠진다 — 그래도 판까지 오면 위젯을 닫는다
        WindowDrag.MakeDraggable(window, layer, () => auroraBox, () => true);
        layer.PreviewMouseLeftButtonDown += (_, e) =>
        {
            historyPopup.Hide();
            if (!ReferenceEquals(e.OriginalSource, layer))
                return;
            e.Handled = true;
            if (hotkeyReady)
                HideWidget();
        };
        window.StateChanged += (_, _) =>
        {
            if (window.WindowState != WindowState.Normal)
                window.WindowState = WindowState.Normal;
        };
        // Alt+F4 는 위젯 창을 닫는 것과 같다
        window.Closing += (_, e) =>
        {
            if (closingAll)
                return;
            e.Cancel = true;
            Close();
        };
        return window;
    }

    private bool closingAll;

    /// <summary>전체화면 수다의 대화 칸 너비 — 창에서 보던 말풍선 폭 그대로</summary>
    private double FullChatWidth() => WindowWidth - Math.Max(0, chatReserve);

    private void ResetDrag()
    {
        foreach (var element in new FrameworkElement[] { root, topBox, auroraBox })
            element.RenderTransform = Transform.Identity;
    }

    /// <summary>할 일 줄은 검색 목록이 입력창 밑에 뜨면 자리를 내주고, 오로라에선 감춘다</summary>
    private void SyncTodoRow()
    {
        var listBelow = resultList.Visibility == Visibility.Visible && !historyUp;
        todoRow.Visibility = listBelow || auroraOn ? Visibility.Collapsed : Visibility.Visible;
        // 오로라에선 목록이 안 보여도 자리를 잡는다 — 입력창이 가운데에서 안 움직이게
        if (resultList.Visibility != Visibility.Visible && !historyUp)
            resultList.Visibility = auroraOn ? Visibility.Hidden : Visibility.Collapsed;
    }

    // ── 화면 갈아끼우기 ──

    private void ShowHome()
    {
        root.Center = null;
        root.Top = topBox;
        inputField.Clear();
        HideResults();
        focusTarget = inputField;
        if (backToAurora && Settings.Load().IsHotkeyAurora)
        {
            aurora = true;
            fullMode = false;
        }
        backToAurora = false;
        ApplyFull();
        FocusLater(inputField);
    }

    private void ShowGoals(string carried)
    {
        root.Top = null;
        root.Center = goalPane;
        focusTarget = goalPane.Input;
        goalPane.EnterWith(carried);
        ApplyFull();
        if (splitAt != null && goalPane.Showing(splitAt[0]))
            ShowSplit(null);
    }

    private void ShowNotepad()
    {
        root.Top = null;
        root.Center = notepadPane;
        focusTarget = notepadPane.Input;
        notepadPane.Enter();
        ApplyFull();
    }

    private void ShowChat()
    {
        if (!KeyReady())
            return;
        root.Top = null;
        root.Center = chatPane;
        focusTarget = chatPane.Input;
        ApplyFull();
        chatPane.Enter();
    }

    /// <summary>수다는 Gemini 없이는 안 굴러가니, 키가 없으면 들어가기 전에 키 창부터 권한다</summary>
    private bool KeyReady()
    {
        if (llm.IsReady)
            return true;
        var choice = Notice.Ask(Front, "Gemini 키가 하나도 없어서 수다를 못 해.\n지금 등록할래?", "키 등록", "나중에");
        if (choice == 0 && KeysDialog.Show(Front, llm, fullMode) && llm.IsReady)
            return true;
        SetPrompt("Gemini 키부터 등록해줘! (keys)");
        return false;
    }

    /// <summary>폰에서 바뀐 기록을 들고 있는 화면들에 다시 읽힌다. 안 읽히면 다음에 저장할 때 옛것으로 덮어 버린다</summary>
    private void TakePhoneRecords(IReadOnlyList<string> files)
    {
        var mine = "partners/" + chatPane.Profile.Id + "/";
        if (files.Contains("prompt-base.json"))
            basePrompt.Reload();
        if (files.Any(f => f.StartsWith(mine, StringComparison.Ordinal)))
        {
            chatPane.Reread();
            if (fullMode && root.Center == chatPane)
                partnerFloat.Refresh(chatPane);
        }
        if (files.Any(f => f.StartsWith("todo/", StringComparison.Ordinal)))
        {
            todoPane.Reread();
            TodoDialog.Reread();
        }
    }

    private ChatPane BuildChat(Settings settings)
    {
        var pane = new ChatPane(llm, settings.TalkingTo, basePrompt, ShowHome, ShowUnread) { OnEscFull = EscFull };
        pane.SetLikingDisplay(settings.ShowLiking, settings.LikingEmojis, settings.LikingReasons);
        pane.SetNoteOptions(settings.SecretNotes, settings.NoteSingleClick);
        pane.SetTypingDelay(settings.TypingDelay, settings.TypingMsPerByte);
        if (chatReserve >= 0)
            ReserveChat(pane, false);
        pane.SetThinking(settings.ChatThinking);
        pane.SetTodoDesk(new ChatPane.TodoDesk
        {
            Items = () =>
            {
                todoPane.EnsureToday();
                return todoPane.Todos.Select(todo => new TodoLine(todo.Id, todo.Content,
                    (todo.Done ? "[x] " : "[ ] ") + TodoText(todo), !todo.Done && todo.DoneOn == null, TodoNote(todo))).ToList();
            },
            Write = w => todoPane.Write(w.Content, w.Due, w.Gain, w.Loss),
            Mark = todoPane.Mark,
            Find = note =>
            {
                return todoPane.Current(note.Id, note.Content) is not { } todo ? null : new ChatHistory.TodoNote
                {
                    Id = todo.Id, Content = todo.Content, Due = todo.DueAt, Gain = TodoDue.Gain(todo), Loss = TodoDue.Loss(todo),
                };
            },
            Erase = todoPane.Erase,
            Edit = (id, e) => e.Drop ? todoPane.Remove(id) : todoPane.Edit(id, e.Content, e.Due, e.Gain, e.Loss),
            PickFile = todoPane.PickFile,
        });
        pane.SetOnMadoka(text =>
        {
            if (Shown && Focused && Front.WindowState != WindowState.Minimized)
                return;
            notify.Show(pane.Nickname, text);
        });
        WirePartner(pane, settings);
        return pane;
    }

    private void WirePartner(ChatPane pane, Settings settings)
    {
        var main = settings.MainPartner;
        pane.SetProactive(main != null && pane.Profile == main);
        pane.SetPartnerPicker(picked =>
        {
            Settings.SaveChatPartner(picked.Id);
            SwitchChat();
        });
    }

    /// <summary>설정대로 상대가 바뀌었으면 수다 화면을 새 상대 것으로 갈아끼운다. 보던 중이면 새 화면으로 바로 들어간다</summary>
    private void SwitchChat()
    {
        var settings = Settings.Load();
        RefreshMascot();
        var next = settings.TalkingTo;
        var showing = root.Center == chatPane;
        if (next == chatPane.Profile)
        {
            WirePartner(chatPane, settings);
            if (partnerFloat.Visibility == Visibility.Visible)
                partnerFloat.Refresh(chatPane);
            return;
        }
        chatPane.Retire();
        var old = chatPane;
        chatPane = BuildChat(settings);
        ShowUnread(0);
        if (showing)
        {
            root.Center = null;
            ShowChat();
        }
        else if (root.Center == old)
        {
            root.Center = null;
        }
    }

    // ── 결과 목록 ──

    private void SetPrompt(string text) => inputField.PromptText = text;

    private void OnTextChanged()
    {
        var results = launcher.Resolve(inputField.Text);
        if (results.Count == 0)
        {
            HideResults();
            return;
        }
        PlaceList(false);
        resultList.SetAll(results);
        resultList.Visibility = Visibility.Visible;
        SyncTodoRow();
        Select(0, 0);
    }

    private List<SearchResult> Items => resultList.Items.ToList();

    private bool ResultsShown => resultList.Visibility == Visibility.Visible;

    /// <summary>빈 입력창에서 ↑ 로 꺼내 보는 최근 명령어 — 입력창 위에, 가장 최근 것이 입력창 바로 위</summary>
    private void ShowHistory(List<History.Entry> entries)
    {
        if (entries.Count == 0)
        {
            SetPrompt("아직 쌓인 기록이 없어! 한 번 쓰고 나면 여기 뜬다");
            return;
        }
        var items = entries.Select(entry => new SearchResult("🕘 " + entry.Cmd, ResultType.History, entry.Cmd, null, entry.Cmd)).ToList();
        items.Reverse();
        resultList.SetAll(items);
        resultList.Visibility = Visibility.Visible;
        PlaceList(true);
        SyncTodoRow();
        var last = items.Count - 1;
        Dispatcher.BeginInvoke(() => Select(last, 0), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 결과 목록을 입력창 밑(검색 결과)이나 위(↑ 기록)에 건다. 평소 화면은 위 여백이 목록보다 좁아서
    /// 창 밖으로 삐져나가도 되게 따로 띄운다 (historyPopup). 오로라는 위 여백이 넉넉해 그 안에 넣는다
    /// </summary>
    private void PlaceList(bool up)
    {
        historyUp = up;
        var floating = up && !auroraOn;
        var rows = Math.Min(ListHeight, resultList.Items.Count * HistoryRow + 2);
        resultList.FixedCellSize = up ? HistoryRow : double.NaN;
        resultList.Height = up ? rows : ListHeight;

        if (historyPopup.Content is Border holder && holder.Child == resultList)
            holder.Child = null;
        topBox.Children.Remove(resultList);
        placing = true;
        historyPopup.Hide();
        placing = false;
        historyUp = up;
        if (floating)
        {
            resultList.Width = inputField.ActualWidth > 0 ? inputField.ActualWidth : inputField.Width;
            ((Border)historyPopup.Content).Child = resultList;
            var at = EmojiPicker.ScreenRect(inputField);
            var y = at.Top - topBox.Spacing - rows;
            if (y < SystemParameters.VirtualScreenTop)
                y = at.Bottom + topBox.Spacing;
            historyPopup.Show(inputField, at.Left, y);
        }
        else
        {
            topBox.Children.Insert(topBox.Children.IndexOf(inputField) + (up ? 0 : 1), resultList);
        }

        if (auroraOn)
        {
            var below = ListHeight + topBox.Spacing;
            var over = up ? rows + topBox.Spacing : 0;
            topBox.Padding = new Thickness(GlowPad, GlowPad + below - over, GlowPad, GlowPad + (up ? below : 0));
        }
        else
        {
            topBox.Padding = new Thickness(0, TopPad, 0, 0);
        }
    }

    private void HideResults()
    {
        resultList.Visibility = Visibility.Collapsed;
        if (historyUp)
            PlaceList(false);
        SyncTodoRow();
    }

    private void Select(int index, int above)
    {
        var count = resultList.Items.Count;
        if (count == 0)
            return;
        index = Math.Clamp(index, 0, count - 1);
        resultList.Select(index);
        resultList.ScrollTo(Math.Max(index - above, 0));
        resultList.ScrollTo(index);
    }

    /// <summary>/top : 많이 쓴 순 랭킹 창. 고르면 입력창에 올라간다</summary>
    private void ShowTop()
    {
        var entries = history.Frequent(TopLimit);
        if (entries.Count == 0)
        {
            SetPrompt("아직 쌓인 기록이 없어! 한 번 쓰고 나면 여기 뜬다");
            return;
        }
        var picked = TopDialog.Show(Front, entries, fullMode);
        if (picked != null)
            SetInput(picked);
        FocusLater(inputField);
    }

    // ── 키 ──

    private void OnInputKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (key == Key.ImeProcessed)
        {
            var real = e.ImeProcessedKey;
            if (real is Key.Enter or Key.Up or Key.Down or Key.Tab)
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => HandleKey(real, alt, false));
            return;
        }
        e.Handled = HandleKey(key, alt, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
    }

    private bool HandleKey(Key key, bool alt, bool ctrl)
    {
        var text = inputField.Text;

        // Ctrl+V 로 그림을 붙여넣으면 구글 렌즈로. 글자면 평소대로 붙여넣기
        if (key == Key.V && ctrl && !alt && Capture.PasteToLens())
            return true;

        switch (key)
        {
            case Key.Escape:
                if (ResultsShown && string.IsNullOrWhiteSpace(text))
                    HideResults();
                else
                    Escape();
                return true;

            case Key.Tab:
                Complete();
                return true;

            case Key.Left when alt || text.Length == 0:
                ShowGoals(text);
                return true;

            // 빈 입력창 맨손 ↓ : 메모장 (오로라 설정이면 기본 위젯에선 오로라로 돌아가는 키)
            case Key.Down when text.Length == 0 && !alt && !ResultsShown:
                if (Settings.Load().IsHotkeyAurora && !auroraOn)
                    ShowAurora();
                else
                    ShowNotepad();
                return true;

            case Key.Right when text.Length == 0:
                ShowChat();
                return true;

            case Key.Down when alt && historyUp && ResultsShown:
                HideResults();
                return true;

            case Key.Down when alt:
                HideResults();
                ShowNotepad();
                return true;

            case Key.Right when alt && !string.IsNullOrWhiteSpace(text):
                history.Record(text);
                launcher.Execute(new SearchResult("🔍 " + text.Trim() + " 검색하기!", ResultType.Google, text.Trim()));
                inputField.Clear();
                HideResults();
                Launched();
                return true;

            case Key.Up when !ResultsShown && string.IsNullOrWhiteSpace(text) && !alt:
                ShowHistory(history.Recent(HistoryLimit));
                return true;
        }

        if (!ResultsShown)
            return false;

        var current = resultList.SelectedIndex;
        var size = resultList.Items.Count;
        switch (key)
        {
            case Key.Down when historyUp && current >= size - 1:
                HideResults();
                return true;
            case Key.Down:
                Select(Math.Min(current + 1, size - 1), 2);
                return true;
            case Key.Up when !alt:
                Select(Math.Max(current - 1, 0), 1);
                return true;
            case Key.Enter:
                Activate(resultList.Selected);
                return true;
        }
        return false;
    }

    /// <summary>
    /// 창 전체 키 (Java 판 씬 필터). 입력칸 밖 ←/→ 로 화면을 오가고, 오로라에선 Alt+↑ 로 기본 위젯, F11 은 전체화면
    /// </summary>
    private void OnWindowKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);

        if (key == Key.Up && alt && auroraOn)
        {
            e.Handled = true;
            LeaveAurora();
            return;
        }
        if (key == Key.F11 && root.Center != goalPane && root.Center != notepadPane)
        {
            e.Handled = true;
            if (!auroraOn)
                SetFullMode(!fullMode);
            return;
        }
        if (key is not (Key.Left or Key.Right))
            return;
        var owner = Keyboard.FocusedElement as DependencyObject;
        if (owner is TextBoxBase)
            return;
        if (goalPane.InMap(owner) && !alt)
            return;
        var screen = root.Center;
        if (screen == goalPane)
        {
            if (key == Key.Right)
            {
                e.Handled = true;
                ShowHome();
            }
        }
        else if (screen == chatPane)
        {
            if (key == Key.Left)
            {
                e.Handled = true;
                chatPane.Exit();
            }
        }
        else if (screen == notepadPane)
        {
            // 메모장에선 ←/→ 로 딴 화면에 안 간다 — 돌아오는 길은 ↑ 하나
        }
        else
        {
            e.Handled = true;
            if (key == Key.Left)
                ShowGoals("");
            else
                ShowChat();
        }
    }

    private void Complete()
    {
        if (!ResultsShown || resultList.Selected is not { } selected || selected.Type == ResultType.Google)
            return;
        if (string.IsNullOrWhiteSpace(selected.Completion))
            return;
        SetInput(selected.Completion);
    }

    private void SetInput(string text)
    {
        inputField.Text = text;
        inputField.CaretIndex = text.Length;
    }

    // ── 실행 ──

    private void Activate(SearchResult? selected)
    {
        if (selected == null)
        {
            inputField.Clear();
            HideResults();
            return;
        }
        if (selected.Type == ResultType.History)
        {
            HideResults();
            SetInput(selected.Primary);
            return;
        }
        if (selected.Type == ResultType.Builtin)
        {
            RunBuiltin(selected);
            return;
        }
        if (selected.Type is ResultType.Folder or ResultType.App)
            launcher.IncrementFrequency(inputField.Text.Trim(), selected.Primary);
        history.Record(inputField.Text);
        launcher.Execute(selected);
        inputField.Clear();
        HideResults();
        Launched();
    }

    private void Launched()
    {
        if (hotkeyReady)
            HideWidget();
    }

    private void RunBuiltin(SearchResult result)
    {
        var builtin = Builtin.Of(result.Primary);
        if (builtin == null)
            return;
        var arg = result.Secondary?.Trim() ?? "";
        inputField.Clear();
        HideResults();

        if (builtin == Builtin.Exit)
            Application.Current.Shutdown();
        else if (builtin == Builtin.Restart)
            Restart();
        else if (builtin == Builtin.Top)
            ShowTop();
        else if (builtin == Builtin.Patch)
            PatchNotesDialog.Show(Front, fullMode);
        else if (builtin == Builtin.Update)
            Updater.CheckNow(Front);
        else if (builtin == Builtin.New)
            AppRegisterDialog.Show(Front, launcher, arg);
        else if (builtin == Builtin.Capture)
            Capture.Start(llm);
        else if (builtin == Builtin.SendFile)
            ShareDialog.Send(Front);
        else if (builtin == Builtin.ReceiveFile)
            ShareDialog.Receive(Front);
        else if (builtin == Builtin.Phone)
            PhoneDialog.Show(Front, phoneSync);
        else if (builtin == Builtin.Settings)
            OpenSettings();
        else if (builtin == Builtin.Scan)
            RescanApps();
        else if (builtin == Builtin.ClearChat)
        {
            var choice = Notice.Ask(Front, chatPane.Nickname + "랑 나눈 얘기를 지울게.\n(호감도랑 기억은 그대로 남아)\n보관함에 남겨둘까?",
                "보관하고 지우기", "그냥 지우기", "취소");
            if (choice is 0 or 1)
            {
                chatPane.ClearChat(choice == 0);
                SetPrompt(choice == 0 ? "보관해두고 지웠어!" : chatPane.Nickname + "랑 나눈 얘기 지웠어!");
            }
        }
        else if (builtin == Builtin.ResetLiking)
        {
            var choice = Notice.Ask(Front, chatPane.Nickname + " 호감도를 0 으로 되돌릴게.\n(지금 " + chatPane.Mind.Liking + ")", "초기화", "취소");
            if (choice == 0)
            {
                chatPane.Mind.ResetLiking();
                SetPrompt("호감도 0 으로 돌려놨어!");
            }
        }
        else if (builtin == Builtin.ChatPrompt || builtin == Builtin.Prompt)
        {
            if (PromptDialog.Show(Front, chatPane))
                SetPrompt(chatPane.Nickname + " 성격 바꿔뒀어!");
        }
        else if (builtin == Builtin.Todo)
        {
            TodoDialog.Show(Front, todoPane, fullMode);
            todoPane.Refresh();
        }
        else if (builtin == Builtin.Keys)
        {
            if (KeysDialog.Show(Front, llm, fullMode))
                SetPrompt(llm.IsReady ? "키 바꿔뒀어!" : "키가 하나도 없어 — LLM 은 쉬어");
        }
        else if (builtin == Builtin.Edit)
        {
            if (arg.Length == 0)
                SetPrompt("고칠 키워드도 같이 쳐줘! (예: edit yt)");
            else
                AppRegisterDialog.Edit(Front, launcher, arg);
        }
        FocusLater(inputField);
    }

    /// <summary>설치된 앱 훑기는 PowerShell 을 부르느라 몇 초 걸려서 뒤에서 돌린다</summary>
    private async void RescanApps()
    {
        SetPrompt("설치된 앱을 훑는 중…");
        var count = await Task.Run(launcher.RescanInstalledApps);
        SetPrompt($"설치된 앱 {count}개를 새로 훑었어!");
    }

    /// <summary>고른 폴더들을 새로 훑는다 — 드라이브 통째로 고르면 한참 걸려서 뒤에서</summary>
    private async void ScanFolders(Settings settings)
    {
        SetPrompt("폴더 훑는 중…");
        var roots = settings.ScanRoots.ToList();
        await Task.Run(() => FolderMapper.Run(roots));
        var count = launcher.ReloadDirs();
        SetPrompt($"폴더 {count}개를 훑었어!");
    }

    /// <summary>훑을 폴더 · 상대 그림 · 할 일 색 · 테마 · 투명도를 고치는 창. 저장하면 바로 바뀐다</summary>
    private void OpenSettings()
    {
        var rootsBefore = Settings.Load().ScanRoots.ToList();
        var settings = SettingsDialog.Show(Front, fullMode, owner => PhoneDialog.Show(owner, phoneSync));
        if (settings == null)
        {
            // 고르는 동안 비춰본 테마 · 투명도를 되돌린다
            ApplySheet();
            auroraWindow.ApplySheet();
            return;
        }

        StyleSheets.Load(settings);
        StyleSheets.Refresh();
        todoPane.SetColors(settings.TodoColors);
        todoPane.Refresh();
        chatPane.SetLikingDisplay(settings.ShowLiking, settings.LikingEmojis, settings.LikingReasons);
        chatPane.SetNoteOptions(settings.SecretNotes, settings.NoteSingleClick);
        chatPane.SetTypingDelay(settings.TypingDelay, settings.TypingMsPerByte);
        chatPane.SetThinking(settings.ChatThinking);
        chatPane.Mind.Reload();
        SwitchChat();
        if (aurora && !settings.IsHotkeyAurora)
            LeaveAurora();
        else
            ApplyFull();
        if (!settings.ScanRoots.SequenceEqual(rootsBefore))
        {
            ScanFolders(settings);
            return;
        }
        SetPrompt("설정 바꿔뒀어!");
    }

    /// <summary>
    /// 다시 켠다. 저장소에서 돌고 있으면 이 창이 꺼진 뒤 dotnet build 를 돌리고 exe 를 다시 띄우는 .bat 을
    /// 창 없이 깨운다 (빌드가 엎어지면 옛 exe 가 그대로 뜬다, 로그는 Home\restart.log). 설치판은 그냥 다시 켠다
    /// </summary>
    private void Restart()
    {
        var exe = Environment.ProcessPath;
        if (exe == null)
        {
            SetPrompt("내 exe 를 못 찾아서 재시작 못 했어");
            return;
        }
        var pid = Environment.ProcessId;
        var project = Paths.RepoRoot == null ? null : Path.Combine(Paths.RepoRoot, "src", "Kyubey", "Kyubey.csproj");
        try
        {
            if (project == null)
            {
                Process.Start(new ProcessStartInfo(exe) { ArgumentList = { "--after", pid.ToString() }, UseShellExecute = false });
            }
            else
            {
                var log = Path.Combine(Paths.Home, "restart.log");
                var bat = Path.Combine(Path.GetTempPath(), AppInfo.Name.ToLowerInvariant() + "-restart.bat");
                File.WriteAllText(bat,
                    "@echo off\r\n" +
                    $":wait\r\ntasklist /fi \"PID eq {pid}\" | find \"{pid}\" >nul && (timeout /t 1 /nobreak >nul & goto wait)\r\n" +
                    $"dotnet build \"{project}\" -c {Configuration} > \"{log}\" 2>&1\r\n" +
                    $"start \"\" \"{exe}\"\r\n");
                Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", bat }, UseShellExecute = false, CreateNoWindow = true });
            }
        }
        catch (Exception e)
        {
            SetPrompt("재시작에 실패했어: " + e.Message);
            return;
        }
        Application.Current.Shutdown();
    }

#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif

    // ── 숨기고 부르기 ──

    private void RegisterHotkeys()
    {
        hotkeys = GlobalHotkey.Register(out var missed,
            new GlobalHotkey.Hotkey(GlobalHotkey.OpenVk(), GlobalHotkey.OpenName(), Toggle),
            // 캡쳐는 위젯 창과 상관없이 혼자 돈다 — 위젯이 떠 있든 숨어 있든 손대지 않는다
            new GlobalHotkey.Hotkey(GlobalHotkey.VK_Z, "Win+Alt+Z", () => Capture.Start(llm)));
        hotkeyReady = !missed.Contains(GlobalHotkey.OpenName());
        if (!hotkeyReady)
            SetPrompt(GlobalHotkey.OpenName() + " 를 못 잡았어 (딴 프로그램이 먼저 쓰나?) — Esc 는 끄기로 둘게");
    }

    /// <summary>Esc: 끄지 않고 숨긴다. 전체화면이면 설정대로 그것부터 푼다. 단축키를 못 걸었으면 끈다</summary>
    private void Escape()
    {
        if (EscFull())
            return;
        if (hotkeyReady)
            HideWidget();
        else
            Application.Current.Shutdown();
    }

    private void Toggle()
    {
        if (!Shown)
            Reveal();
        else if (Focused && Front.WindowState != WindowState.Minimized)
            HideWidget();
        else
            BringToFront();
    }

    /// <summary>다음에 열었을 때 치던 게 남아 있으면 지저분해서 비워둔다 (수다 화면은 안 건드린다)</summary>
    private void HideWidget()
    {
        // 대화 상자가 떠 있을 때 숨으면 그것만 남는다
        if (Modal != null)
            return;
        inputField.Clear();
        HideResults();
        SetPrompt(PromptText);
        ResetDrag();
        // 맞바꾸던 중이면 그만두고 둘 다 내린다
        ++swapTicket;
        swapping = false;
        auroraWindow.Hide();
        Hide();
        Native.Cloak(new WindowInteropHelper(this).Handle, false);
        Native.Cloak(new WindowInteropHelper(auroraWindow).Handle, false);
    }

    public void Reveal()
    {
        if (!Shown)
        {
            var settings = Settings.Load();
            if (settings.IsHotkeyAurora)
                ShowAurora();
            else if (aurora)
                LeaveAurora();
            else if (!fullMode && settings.OpenFullScreen)
                SetFullMode(true);
            Present(Front);
        }
        BringToFront();
    }

    private void BringToFront()
    {
        var front = Front;
        front.WindowState = WindowState.Normal;
        // Activate 만으론 포그라운드 잠금에 자주 씹혀서 잠깐 '항상 위' 로 올렸다 내린다
        front.Topmost = true;
        front.Activate();
        Win.Foreground.Force(new WindowInteropHelper(front).Handle);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            front.Topmost = false;
            if (Modal is { } modal)
            {
                modal.Activate();
                return;
            }
            // 메모를 크게 펴 둔 채면 적는 칸 대신 지금 쓰던 단으로
            var target = focusTarget == notepadPane.Input ? notepadPane.TypingField : focusTarget;
            if (target == chatPane.Input)
                chatPane.FocusInput();
            else
                FocusNow(target ?? inputField);
        });
    }

    private static void FocusNow(FrameworkElement target)
    {
        target.Focus();
        Keyboard.Focus(target);
    }

    private void FocusLater(FrameworkElement target) => Dispatcher.BeginInvoke(() => FocusNow(target), DispatcherPriority.Input);

    /// <summary>할 일 자리의 입력칸(할 일 적기 · 카테고리 이름) 안이면 true</summary>
    private bool InTodoField(DependencyObject? node)
    {
        for (var n = node; n != null && n != todoPane; n = n is Visual ? VisualTreeHelper.GetParent(n) : LogicalTreeHelper.GetParent(n))
        {
            if (n is TextBoxBase)
                return true;
        }
        return false;
    }
}
