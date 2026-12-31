using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Todo;

/// <summary>
/// 할 일 창 (Java 판 TodoDialog 그대로). 투두메이트처럼 위에 한 주 줄이 있고, 날마다 네잎에 남은 개수.
/// 날짜를 누르면 밑에 그날 할 일이 뜬다. 위젯이 전체화면이면 한 달 달력으로 편다 (F11 · 📅 로 바꾼다).
/// ← → 하루씩 · ↑ ↓ 한 주씩. 네잎은 없음 = 빈 것, 다 끝냄 = 체크, 밀려 끝낸 것 섞임 = 노란 세모,
/// 남음 = 검정에 개수, 일주일 지나도 남음 = 빨간 X.
/// </summary>
public sealed class TodoDialog
{
    private static readonly string[] weekdays = { "일", "월", "화", "수", "목", "금", "토" };
    private static readonly Color Pending = TodoPane.ColorOf("#222222");
    private static readonly Color Empty = TodoPane.ColorOf("#d9dde2");
    private static readonly Color Struck = TodoPane.ColorOf("#f2c230");
    private static readonly Color Missed = TodoPane.ColorOf("#e05555");
    private const string Triangle = "M11 6.6 L15.4 14.6 L6.6 14.6 Z";
    private const string Cross = "M7.6 7.6 L14.4 14.4 M14.4 7.6 L7.6 14.4";
    private const int MonthItems = 3;
    private const double FullWidth = 1100;
    private const double FullHeight = 720;
    private const double FullPaneWidth = 360;

    /// <summary>지금 떠 있는 창</summary>
    private static TodoDialog? open;

    public static bool IsOpen => open != null;

    /// <summary>밖에서 할 일 파일을 고쳤을 때 — 떠 있는 창이 옛 내용으로 덮어쓰지 않게 새로 읽힌다</summary>
    public static void Reload() => open?.Select(open.selected);

    private readonly TodoStore store = new();
    private readonly TodoPane pane = new();
    private readonly FxHBox week = new();
    private readonly Grid monthGrid = new();
    private readonly FxLabel month = new("", "notice-title");
    private readonly bool full;
    private FxStage? dialog;
    private static TodoDialog? showing;

    private DateOnly weekStart;
    private (int year, int month) viewMonth;
    private DateOnly selected;
    /// <summary>닫힐 때 반대 모양으로 다시 띄울지</summary>
    private bool toggle;

    private TodoDialog(TodoPane docked, bool full, DateOnly start)
    {
        this.full = full;
        selected = start;
        pane.SetColors(docked.Colors);
        pane.OnDone = docked.OnDone;
        pane.OnPostpone = docked.OnPostpone;
        pane.OnGoalDone = docked.OnGoalDone;
        pane.OnGoalRemove = docked.OnGoalRemove;
        pane.OnLiking = docked.OnLiking;
        pane.OnChange = Draw;
        // 목표 쪼개기 화면은 메인 창에 있어서, 이 창을 닫고 나서 간다
        pane.OnGoal = (goalId, nodeId) =>
        {
            dialog!.Close();
            Application.Current.Dispatcher.BeginInvoke(() => docked.OnGoal(goalId, nodeId));
        };
    }

    /// <summary>창을 띄우고 닫힐 때까지 기다린다. docked 는 입력창 밑 할 일 — 색과 칭찬을 빌려 쓴다</summary>
    public static void Show(Window? owner, TodoPane docked, bool full)
    {
        var date = TodoStore.Today();
        while (true)
        {
            var todo = new TodoDialog(docked, full, date);
            showing = todo;
            todo.Open(owner);
            showing = null;
            if (!todo.toggle)
                return;
            full = !full;
            date = todo.selected;
        }
    }

    /// <summary>떠 있으면 다른 기기에서 바뀐 할 일로 맞춘다</summary>
    public static void Reread() => showing?.pane.Reread();

    private void SwitchView()
    {
        toggle = true;
        dialog!.Close();
    }

    private void Open(Window? owner)
    {
        dialog = new FxStage();
        var prev = Arrow("‹", -1);
        var next = Arrow("›", 1);
        var header = new FxHBox(4, month, FxRegion.Spacer(), prev, next) { Alignment = Pos.CenterLeft };

        Css.Add(week, "todo-week");
        week.Alignment = Pos.Center;
        FxBox.SetGrow(pane, true);

        var hint = new FxLabel(full
            ? "날짜를 누르면 그날 할 일 · ← → 하루씩 · ↑ ↓ 한 주씩 · F11 작게 · Esc 닫기"
            : "← → 하루씩 · ↑ ↓ 한 주씩 · Esc 닫기", "dialog-path-label") { MinWidth = 0 };

        FxBox root;
        if (full)
        {
            BuildMonthGrid();
            var gridBox = Css.Add(new Border { Child = monthGrid }, "todo-month");
            FxBox.SetGrow(gridBox, true);
            var calendar = new FxVBox(12, header, gridBox, hint);
            FxBox.SetGrow(calendar, true);
            pane.Width = FullPaneWidth;
            root = new FxHBox(16, calendar, pane) { Width = FullWidth, Height = FullHeight };
            Css.SetInline(root, "-fx-font-size: 15px;");
        }
        else
        {
            var expand = new FxButton("📅", "todo-week-arrow") { Focusable = false };
            FxTooltip.Install(expand, "크게 보기 (F11)");
            expand.Click += SwitchView;
            var footer = new FxHBox(6, hint, FxRegion.Spacer(), expand) { Alignment = Pos.CenterLeft };
            root = new FxVBox(12, header, week, pane, footer) { Width = 340, Height = 440 };
        }
        Css.Add(root, "dialog-root");
        root.Padding = new Thickness(16);

        dialog.Root = root;
        // 할 일 칸의 Esc 는 그 칸이 먼저 먹는다 — 그 밖에서 Esc 면 창을 닫는다 (FxStage 기본)
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11)
            {
                e.Handled = true;
                SwitchView();
                return;
            }
            var days = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -7, Key.Down => 7, _ => 0 };
            if (days == 0 || Keyboard.FocusedElement is TextBox)
                return;
            e.Handled = true;
            Select(selected.AddDays(days));
        };

        Select(selected);
        dialog.ContentRendered += (_, _) =>
        {
            ClampToScreen(dialog);
            root.Focusable = true;
            root.FocusVisualStyle = null;
            root.Focus();
        };
        open = this;
        try
        {
            dialog.ShowAndWait(owner);
        }
        finally
        {
            open = null;
        }
    }

    /// <summary>작은 위젯 가운데에 큰 달력을 맞추면 화면 밖으로 삐져나갈 수 있어서 화면 안으로 당긴다</summary>
    private static void ClampToScreen(Window popup)
    {
        var area = SystemParameters.WorkArea;
        popup.Left = Math.Max(area.Left, Math.Min(popup.Left, area.Right - popup.ActualWidth));
        popup.Top = Math.Max(area.Top, Math.Min(popup.Top, area.Bottom - popup.ActualHeight));
    }

    /// <summary>‹ › — 평소엔 한 주씩, 전체화면 달력에선 한 달씩</summary>
    private FxButton Arrow(string text, int step)
    {
        var button = new FxButton(text, "todo-week-arrow");
        button.Click += () =>
        {
            if (full)
            {
                var d = new DateOnly(viewMonth.year, viewMonth.month, 1).AddMonths(step);
                viewMonth = (d.Year, d.Month);
            }
            else
                weekStart = weekStart.AddDays(7 * step);
            Draw();
        };
        return button;
    }

    private void Select(DateOnly date)
    {
        selected = date;
        weekStart = date.AddDays(-(int)date.DayOfWeek);
        viewMonth = (date.Year, date.Month);
        pane.Show(date);
        Draw();
    }

    private void Draw()
    {
        if (full)
            DrawMonth();
        else
            DrawWeek();
    }

    private TodoPane.Clover Clover(TodoStore.Day? day, DateOnly date)
    {
        var shown = day?.Shown() ?? new List<TodoStore.Todo>();
        var left = day?.Left() ?? 0;
        TodoPane.Clover clover;
        if (shown.Count == 0)
            clover = new TodoPane.Clover(Empty, false, "");
        else if (left == 0)
        {
            var struck = shown.Any(t => !t.Done && t.Struck(day!.Date));
            clover = struck ? new TodoPane.Clover(Struck, Triangle) : new TodoPane.Clover(TodoPane.ColorOf(pane.Colors[0]), true);
        }
        else if (date <= TodoStore.Today().AddDays(-7))
            clover = new TodoPane.Clover(Missed, Cross);
        else
            clover = new TodoPane.Clover(Pending, true, left.ToString());
        clover.IsHitTestVisible = false;
        return clover;
    }

    private TodoStore.Day? DayOrNull(DateOnly date)
    {
        try
        {
            return store.DayOf(date);
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static string MonthText(DateOnly d) => d.ToString("yyyy년 M월", CultureInfo.GetCultureInfo("ko-KR"));

    private void BuildMonthGrid()
    {
        for (var i = 0; i < 7; i++)
            monthGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        monthGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < 6; i++)
            monthGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
    }

    private void DrawMonth()
    {
        var first = new DateOnly(viewMonth.year, viewMonth.month, 1);
        month.Text = MonthText(first);
        monthGrid.Children.Clear();
        for (var i = 0; i < 7; i++)
        {
            var weekday = new FxLabel(weekdays[i], "todo-week-day") { Alignment = Pos.Center, Margin = new Thickness(2) };
            Grid.SetColumn(weekday, i);
            monthGrid.Children.Add(weekday);
        }
        var today = TodoStore.Today();
        var start = first.AddDays(-(int)first.DayOfWeek);
        for (var i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            var day = DayOrNull(date);

            var number = new FxLabel(date.Day.ToString(), "todo-week-date");
            if (date == today)
                Css.Add(number, "todo-week-today");
            if (date == selected)
                Css.Add(number, "todo-week-selected");
            var top = new FxHBox(number, FxRegion.Spacer(), Clover(day, date)) { Alignment = Pos.CenterLeft };

            var cell = new FxVBox(3, top);
            var todos = day?.Shown() ?? new List<TodoStore.Todo>();
            foreach (var todo in todos.Take(MonthItems))
            {
                var item = new FxLabel(todo.Content, "todo-month-item") { MaxWidth = double.MaxValue };
                if (todo.Done || todo.Struck(day!.Date))
                    Css.Add(item, "todo-month-item-done");
                cell.Add(item);
            }
            if (todos.Count > MonthItems)
                cell.Add(new FxLabel("+" + (todos.Count - MonthItems), "todo-month-more"));
            Css.Add(cell, "todo-month-cell");
            if (date.Month != viewMonth.month || date.Year != viewMonth.year)
                Css.Add(cell, "todo-month-cell-out");
            if (date == selected)
                Css.Add(cell, "todo-month-cell-selected");
            cell.Margin = new Thickness(2);
            cell.MinWidth = 0;
            cell.MinHeight = 0;
            cell.ClipToBounds = true;
            cell.Cursor = Cursors.Hand;
            cell.Background ??= Brushes.Transparent;
            cell.MouseLeftButtonUp += (_, _) => Select(date);
            Grid.SetColumn(cell, i % 7);
            Grid.SetRow(cell, i / 7 + 1);
            monthGrid.Children.Add(cell);
        }
    }

    private void DrawWeek()
    {
        // 주 가운데(수요일)가 든 달을 머리에 단다
        month.Text = MonthText(weekStart.AddDays(3));
        week.Children.Clear();
        var today = TodoStore.Today();
        for (var i = 0; i < 7; i++)
        {
            var date = weekStart.AddDays(i);
            var clover = Clover(DayOrNull(date), date);
            var weekday = new FxLabel(weekdays[i], "todo-week-day");
            var number = new FxLabel(date.Day.ToString(), "todo-week-date");
            if (date == today)
                Css.Add(number, "todo-week-today");
            if (date == selected)
                Css.Add(number, "todo-week-selected");

            var cell = Css.Add(new FxVBox(4, weekday, clover, number) { Alignment = Pos.Center }, "todo-week-cell");
            cell.Cursor = Cursors.Hand;
            cell.Background = Brushes.Transparent;
            FxBox.SetBasis(cell, 0);
            FxBox.SetGrow(cell, true);
            cell.MouseLeftButtonUp += (_, _) => Select(date);
            week.Add(cell);
        }
    }
}
