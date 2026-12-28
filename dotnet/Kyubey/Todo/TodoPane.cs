using IOException = System.IO.IOException;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Todo;

/// <summary>
/// 한 줄 입력창 밑 왼쪽에 붙는 오늘 할 일 (Java 판 TodoPane 그대로).
/// 생김새는 투두메이트 — 카테고리마다 이름표(색 글씨 + ＋) 밑에 할 일을 늘어놓고, 체크칸은 네잎 모양.
/// 이름표 · 할 일을 오른쪽 클릭해서 이름 바꾸기 · 옮기기 · 내일로 미루기 · 지우기.
/// 새로 읽는 건 창에 포커스가 들어올 때뿐이다 (Main 이 Refresh 를 부른다).
/// </summary>
public sealed class TodoPane : FxScroll
{
    public static IReadOnlyList<string> DefaultPalette => TodoColors.DefaultPalette;

    private static readonly Color Undone = (Color)ColorConverter.ConvertFromString(TodoColors.Undone);
    private const string OverdueClass = "todo-text-overdue";
    private const string StruckClass = "todo-text-struck";
    private const string Prompt = "할 일 입력 (Enter)";
    private const string Orphan = "#9b9b9b";

    public enum Milestone { Half, All, Extra }

    private readonly List<Action> renderListeners = new();
    private readonly TodoStore store = new();
    private IReadOnlyList<string> palette = TodoColors.DefaultPalette;

    public Action<TodoStore.Todo, Milestone> OnDone { get; set; } = (_, _) => { };
    public Action<TodoStore.Todo> OnPostpone { get; set; } = _ => { };
    /// <summary>적거나 지우거나 체크해서 저장할 때마다 — 할 일 창이 주간 줄 숫자를 고치게</summary>
    public Action OnChange { get; set; } = () => { };
    /// <summary>할 일 칸이 닫혀 포커스를 놓을 때 — 메인 화면에선 입력창으로 돌려주게</summary>
    public Action OnRelease { get; set; } = () => { };
    /// <summary>"목표로 이동하기" — 목표 id, 칸 id</summary>
    public Action<string, string> OnGoal { get; set; } = (_, _) => { };
    /// <summary>목표에서 내려온 할 일을 체크하거나 풀면 — 목표 맵의 그 칸도</summary>
    public Action<string, string, bool> OnGoalDone { get; set; } = (_, _, _) => { };
    /// <summary>목표에서 내려온 할 일을 손으로 지우면</summary>
    public Action<string, string> OnGoalRemove { get; set; } = (_, _) => { };
    /// <summary>빈 데를 두 번 누르면 — 할 일 창</summary>
    public Action OnOpen { get; set; } = () => { };

    private readonly FxVBox body = new(14);
    private readonly FxLabel status = new("", "todo-hint") { WrapText = true };

    private List<TodoStore.Category> categories = new();
    private TodoStore.Day? day;

    public TodoPane() : base(null, "chat-scroll")
    {
        Content = body;
        FitToWidth = true;
        Focusable = false;
        // 체크칸 · 단추 · 입력칸 말고 아무 데나 두 번 누르면 할 일 창
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2 && !OnControl(e.OriginalSource as DependencyObject))
                OnOpen();
        };
    }

    private bool OnControl(DependencyObject? node)
    {
        for (var n = node; n != null && n != this; n = n is Visual ? VisualTreeHelper.GetParent(n) : LogicalTreeHelper.GetParent(n))
        {
            if (n is Clover or FxButton or TextBox)
                return true;
        }
        return false;
    }

    /// <summary>카테고리 색을 바꾼다. 빈 목록 · null 이면 기본 색. 다음 Refresh 부터</summary>
    public void SetColors(IReadOnlyList<string>? colors) =>
        palette = colors is { Count: > 0 } ? colors.ToList() : TodoColors.DefaultPalette;

    public IReadOnlyList<string> Colors => palette;

    public string RecordDir => TodoStore.Dir;

    public void Refresh() => Show(TodoStore.Today());

    /// <summary>그 날 할 일을 읽어 그린다. 전날 못 끝낸 일을 넘겨받는 건 오늘일 때만</summary>
    public void Show(DateOnly date)
    {
        try
        {
            categories = store.Categories();
            day = store.DayOf(date);
            if (date == TodoStore.Today())
                store.CarryOver(day);
            Render(null);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            categories = new();
            day = null;
            Render("할 일 파일을 못 읽었어: " + e.Message);
        }
    }

    /// <summary>지금 보이는 날. 아직 못 읽었으면 null</summary>
    public DateOnly? Day => day == null ? null : DateOnly.Parse(day.Date);

    /// <summary>지금 보이는 날의 할 일 전부 (없던 게 된 건 빼고)</summary>
    public List<TodoStore.Todo> Todos => day?.Shown() ?? new List<TodoStore.Todo>();

    /// <summary>전날에서 넘어와 아직 못 끝낸 할 일 — 상대가 재촉할 거리</summary>
    public List<TodoStore.Todo> Overdue() =>
        day?.Todos.Where(t => t.Overdue && !t.Done && t.DoneOn == null).ToList() ?? new List<TodoStore.Todo>();

    private void Render(string? warning)
    {
        var byCategory = categories.ToDictionary(c => c.Id, _ => new List<TodoStore.Todo>());
        var orphans = new List<TodoStore.Todo>();
        if (day != null)
        {
            foreach (var todo in day.Shown())
            {
                if (todo.CategoryId != null && byCategory.TryGetValue(todo.CategoryId, out var list))
                    list.Add(todo);
                else
                    orphans.Add(todo);
            }
        }

        body.Children.Clear();
        if (warning != null)
        {
            status.Text = "⚠ " + warning;
            body.Add(status);
        }
        for (var i = 0; i < categories.Count; i++)
        {
            var category = categories[i];
            // 목표 카테고리는 할 일이 없으면 숨긴다
            if (TodoStore.IsGoalCategory(category.Id) && byCategory[category.Id].Count == 0)
                continue;
            body.Add(Group(category, palette[i % palette.Count], byCategory[category.Id]));
        }
        if (orphans.Count > 0)
            body.Add(Group(null, Orphan, orphans));
        foreach (var listener in renderListeners)
            listener();
    }

    /// <summary>카테고리 하나 — 이름표와 그 밑의 할 일들. category 가 null 이면 '기타'</summary>
    private FxVBox Group(TodoStore.Category? category, string color, List<TodoStore.Todo> todos)
    {
        var group = new FxVBox(8);
        var name = new FxLabel(category == null ? "기타" : category.Title, "todo-goal-title");
        Css.SetInline(name, "-fx-text-fill: " + color + ";");

        var chip = Css.Add(new FxHBox(6, name), "todo-goal");
        chip.Alignment = Pos.CenterLeft;
        chip.HorizontalAlignment = HorizontalAlignment.Left;

        if (category != null)
        {
            var plus = new FxButton("+", "todo-goal-add") { Focusable = false };
            plus.Click += () => OpenAdder(group, category, color);
            chip.Add(plus);

            var menu = new FxContextMenu(
                new FxMenuItem("이름 바꾸기", () => OpenRename(group, chip, category)),
                new FxMenuItem("카테고리 지우기", () => RemoveCategory(category)));
            chip.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                menu.ShowAtMouse(chip);
            };
        }

        group.Add(chip);
        foreach (var todo in todos)
            group.Add(Row(todo, color));
        return group;
    }

    /// <summary>할 일 한 줄: 네잎 체크칸 · 내용</summary>
    private FxHBox Row(TodoStore.Todo todo, string color)
    {
        var clover = new Clover(ColorOf(color), todo.Done);
        var text = new FxLabel(todo.Content, "todo-text") { WrapText = true };
        MarkText(text, todo);
        FxBox.SetGrow(text, true);

        var row = Css.Add(new FxHBox(10, clover, text), "todo-row");
        row.Alignment = Pos.CenterLeft;

        clover.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Flip(todo, () =>
            {
                clover.Set(todo.Done);
                MarkText(text, todo);
            });
        };

        var postpone = new FxMenuItem("내일로 미루기", () => Postpone(todo));
        var menu = new FxContextMenu(
            new FxMenuItem("이름 바꾸기", () => OpenTodoRename(row, text, todo)),
            MoveMenu(todo),
            postpone,
            new FxMenuItem("지우기", () =>
            {
                day!.Todos.Remove(todo);
                Render(null);
                SaveDay();
                if (todo.GoalId != null && todo.GoalNode != null)
                    OnGoalRemove(todo.GoalId, todo.GoalNode);
            }));
        if (todo.GoalId != null && todo.GoalNode != null)
            menu.Items.Insert(0, new FxMenuItem("목표로 이동하기", () => OnGoal(todo.GoalId, todo.GoalNode)));
        row.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            postpone.Disabled = todo.Done || todo.DoneOn != null || DateOnly.Parse(day!.Date) < TodoStore.Today();
            menu.ShowAtMouse(row);
        };
        return row;
    }

    /// <summary>체크칸을 누른 것 — 끝냄 · 안 끝냄을 뒤집는다. drawn 은 저장 전에 화면을 맞추는 일</summary>
    private void Flip(TodoStore.Todo todo, Action drawn)
    {
        var done = !todo.Done;
        try
        {
            store.MarkDone(day!, todo, done ? DateOnly.Parse(day!.Date) : null);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            ShowWarning("다른 날 기록을 못 고쳤어: " + ex.Message);
        }
        drawn();
        var milestone = todo.Done ? MilestoneOf(todo) : null;
        SaveDay();
        if (milestone != null)
            OnDone(todo, milestone.Value);
        if (todo.GoalId != null && todo.GoalNode != null)
        {
            OnGoalDone(todo.GoalId, todo.GoalNode, todo.Done);
            Show(DateOnly.Parse(day!.Date));
            OnChange();
        }
    }

    /// <summary>딴 데(오로라)에서 체크칸을 누른 것 — 여기서 누른 것과 똑같이. 지금 보이는 날 것이 아니면 아무 일도 없다</summary>
    public void Toggle(TodoStore.Todo todo)
    {
        if (day == null || !day.Todos.Contains(todo))
            return;
        Flip(todo, () => { });
        Render(null);
    }

    /// <summary>할 일의 카테고리 색 — 이 판에서 칠하는 색 그대로</summary>
    public string ColorOf(TodoStore.Todo todo)
    {
        for (var i = 0; i < categories.Count; i++)
        {
            if (categories[i].Id == todo.CategoryId)
                return palette[i % palette.Count];
        }
        return Orphan;
    }

    /// <summary>새로 그리거나 저장할 때마다 — 할 일을 따로 띄우는 데(오로라)가 따라 맞추게</summary>
    public void AddOnRender(Action listener) => renderListeners.Add(listener);

    private void OpenTodoRename(FxHBox row, FxLabel text, TodoStore.Todo todo)
    {
        var field = InlineField(Prompt);
        field.Text = todo.Content;
        FxBox.SetGrow(field, true);
        var at = row.Children.IndexOf(text);
        row.Children.RemoveAt(at);
        row.Children.Insert(at, field);
        var closed = false;
        void Close()
        {
            if (closed)
                return;
            closed = true;
            var i = row.Children.IndexOf(field);
            if (i >= 0)
            {
                row.Children.RemoveAt(i);
                row.Children.Insert(i, text);
            }
        }
        OnKeys(field, () =>
        {
            Close();
            OnRelease();
        }, content =>
        {
            todo.Content = content;
            text.Text = content;
            Close();
            SaveDay();
            OnRelease();
        });
        field.LostKeyboardFocus += (_, _) =>
        {
            Close();
            OnRelease();
        };
        Dispatcher.BeginInvoke(() =>
        {
            field.Focus();
            field.SelectAll();
        });
    }

    /// <summary>"카테고리 옮기기" 밑에 지금 카테고리 말고 다른 카테고리를 늘어놓는다 (목표 카테고리는 뺀다)</summary>
    private FxMenu MoveMenu(TodoStore.Todo todo)
    {
        var move = new FxMenu("카테고리 옮기기");
        foreach (var category in categories)
        {
            if (category.Id == todo.CategoryId || TodoStore.IsGoalCategory(category.Id))
                continue;
            move.Sub.Items.Add(new FxMenuItem(category.Title, () => MoveTodo(todo, category)));
        }
        move.Disabled = move.Sub.Items.Count == 0;
        return move;
    }

    private void MoveTodo(TodoStore.Todo todo, TodoStore.Category category)
    {
        todo.CategoryId = category.Id;
        todo.Category = category.Title;
        SaveDay();
        Render(null);
    }

    private void Postpone(TodoStore.Todo todo)
    {
        try
        {
            store.Postpone(day!, todo);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            ShowWarning("내일로 못 미뤘어: " + ex.Message);
            return;
        }
        SaveDay();
        Render(null);
        OnPostpone(todo);
    }

    /// <summary>
    /// 방금 끝내서 칭찬할 때가 됐는지 — 절반 끝냈을 때(두 개 이상, 하루 한 번) · 다 끝냈을 때(하루 한 번) ·
    /// 다 끝낸 뒤 새로 적은 걸 끝냈을 때(그 할 일마다 한 번). 저장은 부른 쪽이
    /// </summary>
    private Milestone? MilestoneOf(TodoStore.Todo todo)
    {
        if (todo.Late)
        {
            if (todo.Praised)
                return null;
            todo.Praised = true;
            return Milestone.Extra;
        }
        var finished = day!.Finished();
        var total = finished + day.Left();
        if (finished == total && !day.AllPraised)
        {
            day.AllPraised = true;
            day.HalfPraised = true;
            return Milestone.All;
        }
        if (total >= 2 && finished * 2 >= total && !day.HalfPraised)
        {
            day.HalfPraised = true;
            return Milestone.Half;
        }
        return null;
    }

    /// <summary>넘어온 할 일은 끝낼 때까지 진한 핑크, 나중 날에 끝낸 걸 그 전 날에서 보면 취소선</summary>
    private void MarkText(FxLabel text, TodoStore.Todo todo)
    {
        Css.Remove(text, OverdueClass, StruckClass);
        if (todo.Struck(day!.Date))
            Css.Add(text, StruckClass);
        else if (todo.Overdue && !todo.Done)
            Css.Add(text, OverdueClass);
    }

    /// <summary>＋ 를 누르면 그 카테고리 이름표 바로 밑에 칸이 열린다. Enter 넣기 · Esc / 딴 데 누르면 닫기</summary>
    private void OpenAdder(FxVBox group, TodoStore.Category category, string color)
    {
        foreach (var node in group.Children)
        {
            if (node is FxTextField open)
            {
                open.Focus();
                return;
            }
        }
        var field = InlineField(Prompt);
        group.Children.Insert(1, field);
        OnKeys(field, () =>
        {
            group.Children.Remove(field);
            OnRelease();
        }, content =>
        {
            field.Clear();
            var todo = store.NewTodo(category, content);
            todo.Late = day!.AllPraised;
            day.Todos.Add(todo);
            group.Add(Row(todo, color));
            SaveDay();
        });
        field.LostKeyboardFocus += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(field.Text) && group.Children.Contains(field))
            {
                group.Children.Remove(field);
                OnRelease();
            }
        };
        Dispatcher.BeginInvoke(() => field.Focus());
    }

    private void OpenRename(FxVBox group, FxHBox chip, TodoStore.Category category)
    {
        var field = InlineField("카테고리 이름 (Enter)");
        field.Text = category.Title;
        var at = group.Children.IndexOf(chip);
        group.Children.RemoveAt(at);
        group.Children.Insert(at, field);
        var closed = false;
        void Close()
        {
            if (closed)
                return;
            closed = true;
            var i = group.Children.IndexOf(field);
            if (i >= 0)
            {
                group.Children.RemoveAt(i);
                group.Children.Insert(i, chip);
            }
        }
        OnKeys(field, () =>
        {
            Close();
            OnRelease();
        }, title =>
        {
            closed = true;
            category.Title = title;
            SaveCategories();
            Render(null);
            OnRelease();
        });
        field.LostKeyboardFocus += (_, _) =>
        {
            Close();
            OnRelease();
        };
        Dispatcher.BeginInvoke(() =>
        {
            field.Focus();
            field.SelectAll();
        });
    }

    /// <summary>카테고리만 지운다. 오늘 거기 있던 할 일은 '기타' 로 남는다</summary>
    private void RemoveCategory(TodoStore.Category category)
    {
        categories.Remove(category);
        SaveCategories();
        Render(null);
    }

    private static FxTextField InlineField(string prompt) => new("", "todo-input") { PromptText = prompt };

    /// <summary>Esc 면 close, Enter 면 앞뒤 공백 뗀 글자로 submit (비었으면 무시)</summary>
    private static void OnKeys(FxTextField field, Action close, Action<string> submit)
    {
        field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                close();
            }
            else if (e.Key == Key.Enter || (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Enter))
            {
                e.Handled = true;
                // 한글 조합이 끝난 뒤의 글자로
                field.Dispatcher.BeginInvoke(() =>
                {
                    var text = field.Text.Trim();
                    if (text.Length > 0)
                        submit(text);
                }, System.Windows.Threading.DispatcherPriority.Input);
            }
        };
    }

    /// <summary>
    /// 목표 맵에서 칸을 끝냈을 때 — 그 칸에서 내려온 오늘 할 일을 손으로 체크한 것처럼 (사본 · 칭찬까지).
    /// 지난 날에만 남은 건 TodoStore.MarkGoalPast 가. done 이 false 면 오늘 끝낸 것만 푼다
    /// </summary>
    public void FinishGoal(string goalId, List<string> nodeIds, bool done)
    {
        Refresh();
        if (day == null)
            return;
        var on = day.Date;
        var today = new HashSet<string>();
        Milestone? milestone = null;
        TodoStore.Todo? praised = null;
        var changed = false;
        try
        {
            foreach (var todo in day.Shown())
            {
                if (!TodoStore.FromGoal(todo, goalId, nodeIds))
                    continue;
                today.Add(todo.Id);
                if (done ? todo.DoneOn != null : on != todo.DoneOn)
                    continue;
                store.MarkDone(day, todo, done ? DateOnly.Parse(on) : null);
                changed = true;
                if (todo.Done && MilestoneOf(todo) is { } m)
                {
                    milestone = m;
                    praised = todo;
                }
            }
            if (changed)
                SaveDay();
            if (store.MarkGoalPast(goalId, nodeIds, done, today))
                changed = true;
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            ShowWarning("다른 날 기록을 못 고쳤어: " + e.Message);
        }
        if (!changed)
            return;
        Render(null);
        OnChange();
        if (milestone != null)
            OnDone(praised!, milestone.Value);
    }

    private void SaveDay()
    {
        if (day == null)
            return;
        try
        {
            // 카테고리 이름이 바뀌었으면 오늘 기록에도 새 이름을 적는다
            var titles = categories.ToDictionary(c => c.Id, c => c.Title);
            foreach (var todo in day.Todos)
                todo.Category = todo.CategoryId != null && titles.TryGetValue(todo.CategoryId, out var t) ? t : todo.Category;
            store.SaveDay(day);
            OnChange();
            foreach (var listener in renderListeners)
                listener();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowWarning("할 일을 못 적었어: " + e.Message);
        }
    }

    private void SaveCategories()
    {
        try
        {
            store.SaveCategories(categories);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowWarning("카테고리를 못 적었어: " + e.Message);
            return;
        }
        if (day != null && day.Todos.Count > 0)
            SaveDay();
    }

    private void ShowWarning(string text)
    {
        status.Text = "⚠ " + text;
        if (!body.Children.Contains(status))
            body.Children.Insert(0, status);
    }

    internal static Color ColorOf(string hex) => CssValues.ColorOf(hex) ?? System.Windows.Media.Colors.Gray;

    /// <summary>
    /// 투두메이트 체크칸 — 동그라미 넷을 겹친 네잎. 한 건 카테고리 색에 흰 체크.
    /// 할 일 창 날짜 칸에선 체크 대신 남은 개수(count)나 다른 흰 표시(mark)를 얹는다
    /// </summary>
    public sealed class Clover : Grid
    {
        private readonly Color color;
        private readonly List<Ellipse> leaves = new();
        private readonly Path check = new()
        {
            Data = Geometry.Parse("M6.5 11.5 L9.8 14.6 L15.6 8.2"),
            Stroke = Brushes.White,
            StrokeThickness = 2.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };

        public Clover(Color color, bool done)
        {
            this.color = color;
            var shape = new Canvas { Width = 22, Height = 22 };
            foreach (var (x, y) in new[] { (7.0, 7.0), (15.0, 7.0), (7.0, 15.0), (15.0, 15.0) })
            {
                var leaf = new Ellipse { Width = 14, Height = 14 };
                Canvas.SetLeft(leaf, x - 7);
                Canvas.SetTop(leaf, y - 7);
                leaves.Add(leaf);
                shape.Children.Add(leaf);
            }
            var checkHost = new Canvas { Width = 22, Height = 22 };
            checkHost.Children.Add(check);
            Children.Add(shape);
            Children.Add(checkHost);
            Width = 22;
            Height = 22;
            Cursor = Cursors.Hand;
            Background = Brushes.Transparent;
            Set(done);
        }

        /// <summary>날짜 칸 — 체크 대신 남은 개수를 흰 글씨로 (count 가 null 이면 체크)</summary>
        public Clover(Color color, bool filled, string? count) : this(color, filled)
        {
            if (count == null)
                return;
            check.Visibility = Visibility.Hidden;
            var number = new FxLabel(count, "todo-week-count") { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            number.Alignment = Pos.Center;
            Children.Add(number);
            Cursor = Cursors.Arrow;
        }

        /// <summary>날짜 칸 — 체크 대신 다른 흰 표시 (세모 · X 같은 경로)</summary>
        public Clover(Color color, string mark) : this(color, true)
        {
            check.Data = Geometry.Parse(mark);
            Cursor = Cursors.Arrow;
        }

        public void Set(bool done)
        {
            foreach (var leaf in leaves)
                leaf.Fill = new SolidColorBrush(done ? color : Undone);
            check.Visibility = done ? Visibility.Visible : Visibility.Hidden;
        }
    }
}
