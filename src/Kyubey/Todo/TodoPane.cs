using File = System.IO.File;
using IOException = System.IO.IOException;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Kyubey.Chat;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Sync;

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
    private const string AddPrompt = "할 일 (Enter) · 마감은 ~18:30";
    private const string YuukaOnly = "유우카가 적어 준 일이라 유우카만 체크할 수 있어. 다 했으면 유우카한테 말해줘";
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
    /// <summary>마감 때문에 호감도가 움직일 때 — 상대, 움직일 만큼, 할 일, 체크를 풀어 되돌리는 것인지</summary>
    public Action<ChatProfile, int, TodoStore.Todo, bool> OnLiking { get; set; } = (_, _, _, _) => { };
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

    /// <summary>다른 기기에서 바뀐 할 일로 맞춘다. 칸에 뭘 치는 중이면 다 치고 나서 그린다</summary>
    public void Reread()
    {
        if (Day is not { } date || day == null)
            return;
        try
        {
            var fresh = store.DayOf(date);
            Adopt.Into(day.Todos, fresh.Todos, t => t.Id);
            day.HalfPraised = fresh.HalfPraised;
            day.AllPraised = fresh.AllPraised;
            Adopt.Into(categories, store.Categories(), c => c.Id);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            ShowWarning("할 일 파일을 못 읽었어: " + e.Message);
            return;
        }
        if (!(IsKeyboardFocusWithin && Keyboard.FocusedElement is TextBox))
            Render(null);
        OnChange();
    }

    /// <summary>지금 보이는 날. 아직 못 읽었으면 null</summary>
    public DateOnly? Day => day == null ? null : DateOnly.Parse(day.Date);

    /// <summary>지금 보이는 날의 할 일 전부 (없던 게 된 건 빼고)</summary>
    public List<TodoStore.Todo> Todos => day?.Shown() ?? new List<TodoStore.Todo>();

    /// <summary>전날에서 넘어와 아직 못 끝낸 할 일 — 상대가 재촉할 거리</summary>
    public List<TodoStore.Todo> Overdue() =>
        day?.Todos.Where(t => t.Overdue && t.Behind && !t.Done && t.DoneOn == null).ToList() ?? new List<TodoStore.Todo>();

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
            // 목표 · 유우카 카테고리는 할 일이 없으면 숨긴다
            if (TodoStore.IsAutoCategory(category.Id) && byCategory[category.Id].Count == 0)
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
            if (!TodoStore.IsYuukaCategory(category.Id))
            {
                var plus = new FxButton("+", "todo-goal-add") { Focusable = false };
                plus.Click += () => OpenAdder(group, category, color);
                chip.Add(plus);
            }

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

    /// <summary>할 일 한 줄: 네잎 체크칸 · 내용 (마감이 있으면 그 밑에 마감과 호감도)</summary>
    private FxHBox Row(TodoStore.Todo todo, string color)
    {
        var clover = new Clover(ColorOf(color), todo.Done);
        var text = new FxLabel(todo.Content, "todo-text") { WrapText = true };
        MarkText(text, todo);
        var due = new FxLabel("", "todo-due") { WrapText = true };
        MarkDue(due, todo);
        var words = new FxVBox(0, text, due);
        FxBox.SetGrow(words, true);

        var row = Css.Add(new FxHBox(10, clover, words), "todo-row");
        row.Alignment = Pos.CenterLeft;
        if (todo.FromYuuka)
        {
            clover.Cursor = Cursors.Arrow;
            FxTooltip.Install(clover, YuukaOnly);
        }

        clover.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (todo.FromYuuka)
            {
                ShowWarning(YuukaOnly);
                return;
            }
            Flip(todo, () =>
            {
                clover.Set(todo.Done);
                MarkText(text, todo);
                MarkDue(due, todo);
            });
        };

        var postpone = new FxMenuItem("내일로 미루기", () => Postpone(todo));
        var setDue = new FxMenuItem(todo.DueAt == 0 ? "마감 정하기" : "마감 바꾸기", () => OpenDue(words, due, todo));
        var dropDue = new FxMenuItem("마감 없애기", () => SetDue(todo, 0));
        var menu = new FxContextMenu(
            new FxMenuItem("이름 바꾸기", () => OpenTodoRename(words, text, todo)),
            MoveMenu(todo),
            setDue,
            dropDue,
            WatchItem(todo),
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
            setDue.Disabled = !CanSetDue(todo);
            dropDue.Disabled = todo.DueAt == 0 || !CanSetDue(todo);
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
        var liking = Settle(todo);
        drawn();
        var milestone = todo.Done ? MilestoneOf(todo) : null;
        if (SaveDay())
            liking?.Invoke();
        if (milestone != null)
            OnDone(todo, milestone.Value);
        if (todo.GoalId != null && todo.GoalNode != null)
        {
            OnGoalDone(todo.GoalId, todo.GoalNode, todo.Done);
            Show(DateOnly.Parse(day!.Date));
            OnChange();
        }
    }

    /// <summary>
    /// 마감을 지켰는지 넘겼는지 보고 움직인 호감도를 할 일(과 사본들)에 적는다. 움직일 게 없으면 null.
    /// 돌려준 건 오늘 파일까지 저장한 뒤에 부른다 — 저장을 못 했는데 호감도만 자꾸 움직이지 않게
    /// </summary>
    private Action? Settle(TodoStore.Todo todo)
    {
        var delta = TodoDue.Change(todo, Days.NowMs());
        if (delta == 0)
            return null;
        var undone = todo.Liking != 0;
        var who = undone ? ChatProfile.Of(todo.LikingWho) ?? ChatProfile.Yuuka : ChatProfile.Yuuka;
        try
        {
            store.EachCopy(day!, todo, (t, _) =>
            {
                t.Liking = undone ? 0 : delta;
                t.LikingWho = undone ? null : who.Id;
            });
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            ShowWarning("다른 날 기록을 못 고쳤어: " + ex.Message);
        }
        return () => OnLiking(who, delta, todo, undone);
    }

    /// <summary>유우카가 적어 준 일을 안 끝낸 채 마감을 넘겼으면 호감도를 깎는다 (1분마다 · 위젯에 들어올 때)</summary>
    public void SettleMissed()
    {
        EnsureToday();
        if (day == null)
            return;
        var changes = day.Shown().Select(Settle).OfType<Action>().ToList();
        if (changes.Count == 0)
            return;
        var saved = SaveDay();
        Render(null);
        TodoDialog.Reload();
        if (saved)
            changes.ForEach(change => change());
    }

    /// <summary>딴 데(오로라)에서 체크칸을 누른 것 — 여기서 누른 것과 똑같이. 지금 보이는 날 것이 아니거나 유우카가 적어 준 거면 아무 일도 없다</summary>
    public void Toggle(TodoStore.Todo todo)
    {
        if (!todo.FromYuuka)
            FlipShown(todo);
    }

    private void FlipShown(TodoStore.Todo todo)
    {
        if (day == null || !day.Todos.Contains(todo))
            return;
        Flip(todo, () => { });
        Render(null);
    }

    // ── 유우카가 말을 듣고 고치는 것 (ChatPane.TodoDesk) — 늘 오늘 것만 ──

    /// <summary>메모리에 든 게 오늘 것이 아니거나 할 일 창이 파일을 고쳤을 수 있으면 새로 읽는다</summary>
    public void EnsureToday()
    {
        if (day == null || day.Date != Days.Iso(TodoStore.Today()) || TodoDialog.IsOpen)
            Refresh();
    }

    private TodoStore.Todo? Find(string id)
    {
        EnsureToday();
        return day?.Shown().FirstOrDefault(t => t.Id == id);
    }

    /// <summary>
    /// 오늘 할 일로 유우카 카테고리에 적고 그 id 를 돌려준다. 카테고리가 없으면 만든다. due 는 마감 (0 이면 없이), gain · loss 는 유우카가 정한 호감도 폭 (0 이면 기본).
    /// 똑같은 게 아직 남아 있거나 못 적었으면 null
    /// </summary>
    public string? Write(string content, long due, int gain = 0, int loss = 0)
    {
        EnsureToday();
        if (day == null || day.Shown().Any(t => !t.Done && t.DoneOn == null && t.Content.Trim() == content))
            return null;
        var category = categories.FirstOrDefault(c => TodoStore.IsYuukaCategory(c.Id));
        if (category == null)
        {
            category = new TodoStore.Category { Id = TodoStore.YuukaCategory, Title = TodoStore.YuukaCategoryTitle };
            categories.Add(category);
            SaveCategories();
        }
        var todo = store.NewTodo(category, content);
        todo.DueAt = due;
        todo.Gain = gain;
        todo.Loss = loss;
        todo.Late = day.AllPraised;
        day.Todos.Add(todo);
        Render(null);
        SaveDay();
        TodoDialog.Reload();
        return todo.Id;
    }

    /// <summary>유우카가 체크하거나 푼다 — 유우카가 적어 준 것도 된다. 이미 그 상태거나 없으면 false</summary>
    public bool Mark(string id, bool done)
    {
        if (Find(id) is not { } todo || todo.Done == done || done && todo.DoneOn != null)
            return false;
        FlipShown(todo);
        TodoDialog.Reload();
        return true;
    }

    /// <summary>
    /// 유우카가 아직 안 끝낸 오늘 할 일을 고친다 — 내용이 null 이면 그대로, 마감이 null 이면 그대로 (0 이면 없앤다), 폭이 0 이면 그대로.
    /// 유우카가 적어 준 일의 마감은 넘긴 뒤엔 못 바꾼다. 되돌리는 일을 돌려주고, 바뀐 게 없으면 null
    /// </summary>
    public Action? Edit(string id, string? content, long? due, int gain, int loss)
    {
        // 마감이 막 지났으면 미루기 전에 셈부터
        SettleMissed();
        if (Find(id) is not { } todo || todo.Done || todo.DoneOn != null)
            return null;
        var old = (todo.Content, todo.DueAt, todo.Gain, todo.Loss);
        var next = old;
        if (content != null)
            next.Content = content;
        if (todo.Liking == 0)
        {
            next.DueAt = due ?? old.DueAt;
            if (next.DueAt == 0)
                next.Gain = next.Loss = 0;
            else if (todo.FromYuuka && gain > 0 && loss > 0)
                (next.Gain, next.Loss) = (gain, loss);
        }
        if (next == old || !Rewrite(todo, next.Content, next.DueAt, next.Gain, next.Loss))
            return null;
        return () =>
        {
            if (Find(id) is not { } now)
                return;
            // 그새 마감 셈이 끝났으면 마감과 폭은 그대로 둔다
            if (now.Liking == 0)
                Rewrite(now, old.Content, old.DueAt, old.Gain, old.Loss);
            else
                Rewrite(now, old.Content, now.DueAt, now.Gain, now.Loss);
        };
    }

    private bool Rewrite(TodoStore.Todo todo, string content, long due, int gain, int loss)
    {
        todo.Content = content;
        try
        {
            store.EachCopy(day!, todo, (t, _) => (t.DueAt, t.Gain, t.Loss) = (due, gain, loss));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            ShowWarning("다른 날 기록을 못 고쳤어: " + ex.Message);
        }
        Render(null);
        var saved = SaveDay();
        TodoDialog.Reload();
        return saved;
    }

    /// <summary>유우카가 아직 안 끝낸 오늘 할 일을 뺀다. 되돌리는 일을 돌려주고, 못 뺐으면 null. 목표에서 내려온 건 목표 맵과 이어져 있어서 안 뺀다</summary>
    public Action? Remove(string id)
    {
        SettleMissed();
        if (Find(id) is not { } todo || todo.Done || todo.DoneOn != null || todo.GoalId != null)
            return null;
        var at = day!.Todos.IndexOf(todo);
        day.Todos.RemoveAt(at);
        Render(null);
        var saved = SaveDay();
        TodoDialog.Reload();
        if (!saved)
            return null;
        return () =>
        {
            EnsureToday();
            if (day == null || day.Todos.Any(t => t.Id == id))
                return;
            day.Todos.Insert(Math.Min(at, day.Todos.Count), todo);
            Render(null);
            SaveDay();
            TodoDialog.Reload();
        };
    }

    /// <summary>채팅 카드가 가리키는 오늘 할 일. id 를 안 적던 처음 카드(빈 글)면 유우카가 적어 준 것 중 내용이 같은 것</summary>
    public TodoStore.Todo? Current(string id, string content)
    {
        EnsureToday();
        return day?.Shown().FirstOrDefault(t => id.Length > 0 ? t.Id == id : t.FromYuuka && t.Content == content);
    }

    /// <summary>방금 적은 것을 도로 뺀다</summary>
    public void Erase(string id)
    {
        if (Find(id) is not { } todo)
            return;
        day!.Todos.Remove(todo);
        Render(null);
        SaveDay();
        TodoDialog.Reload();
    }

    /// <summary>지켜볼 파일을 고르게 한다. 지금 모습은 이미 아는 걸로 치고, 다음 저장부터 본다</summary>
    public bool PickFile(string id)
    {
        if (Find(id) is not { } todo)
            return false;
        return PickFile(todo);
    }

    private bool PickFile(TodoStore.Todo todo)
    {
        var chooser = new Microsoft.Win32.OpenFileDialog { Title = "\"" + todo.Content + "\" — 지켜볼 파일 고르기", Filter = "모든 파일|*.*" };
        if (chooser.ShowDialog(Window.GetWindow(this)) != true)
            return false;
        // 고르는 사이 새로 읽혔을 수 있으니 지금 들고 있는 것에 적는다
        var now = day?.Todos.FirstOrDefault(t => t.Id == todo.Id);
        if (now == null)
            return false;
        now.WatchFile = chooser.FileName;
        now.WatchSeen = WrittenAt(chooser.FileName);
        now.WatchAsked = 0;
        SaveDay();
        return true;
    }

    /// <summary>파일을 지켜보는 아직 안 끝낸 오늘 할 일들</summary>
    public List<TodoStore.Todo> Watched()
    {
        EnsureToday();
        return day?.Shown().Where(t => t.WatchFile != null && !t.Done && t.DoneOn == null).ToList() ?? new List<TodoStore.Todo>();
    }

    /// <summary>writtenAt 까지 고친 걸 두고 다 했냐고 물었다고 적는다</summary>
    public void Asked(string id, long writtenAt)
    {
        if (Find(id) is not { } todo)
            return;
        todo.WatchSeen = writtenAt;
        todo.WatchAsked = Days.NowMs();
        SaveDay();
        TodoDialog.Reload();
    }

    /// <summary>파일을 마지막으로 고친 때 (epoch ms). 없거나 못 보면 0</summary>
    public static long WrittenAt(string path)
    {
        try
        {
            return File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds() : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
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

    private void OpenTodoRename(FxVBox words, FxLabel text, TodoStore.Todo todo) =>
        OpenInstead(words, text, Prompt, todo.Content, content =>
        {
            todo.Content = content;
            text.Text = content;
            SaveDay();
            return true;
        });

    /// <summary>마감 칸을 연다 — 못 읽는 글자면 칸을 그대로 두고 알려준다</summary>
    private void OpenDue(FxVBox words, FxLabel due, TodoStore.Todo todo) =>
        OpenInstead(words, due, "마감 (" + TodoDue.Example + ")", todo.DueAt == 0 ? "" : TodoDue.Text(todo.DueAt, DateTime.Now), text =>
        {
            if (TodoDue.Parse(text, DateTime.Now) is not { } at)
            {
                ShowWarning("마감을 못 읽었거나 이미 지난 때야. 이렇게 적어줘: " + TodoDue.Example);
                return false;
            }
            SetDue(todo, at);
            return true;
        });

    /// <summary>마감을 손댈 수 있는지 — 아직 안 끝낸 것만. 유우카가 적어 준 건 못 고친다</summary>
    private bool CanSetDue(TodoStore.Todo todo) =>
        day != null && !todo.FromYuuka && !todo.Done && todo.DoneOn == null && todo.Liking == 0
        && DateOnly.Parse(day.Date) >= TodoStore.Today();

    private void SetDue(TodoStore.Todo todo, long due)
    {
        if (!CanSetDue(todo))
            return;
        try
        {
            store.EachCopy(day!, todo, (t, _) => t.DueAt = due);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            ShowWarning("다른 날 기록을 못 고쳤어: " + ex.Message);
        }
        SaveDay();
        Render(null);
    }

    /// <summary>row 안의 text 자리에 입력칸을 잠깐 놓는다. Enter 면 submit — 거짓을 돌려주면 칸을 그대로 둔다. Esc / 딴 데 누르면 닫기</summary>
    private void OpenInstead(FxVBox row, FxLabel text, string prompt, string initial, Func<string, bool> submit)
    {
        var at = row.Children.IndexOf(text);
        if (at < 0)
            return;
        var field = InlineField(prompt);
        field.Text = initial;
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
            if (!submit(content))
                return;
            Close();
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

    /// <summary>"카테고리 옮기기" 밑에 지금 카테고리 말고 다른 카테고리를 늘어놓는다 (목표 · 유우카 카테고리는 뺀다). 유우카가 적어 준 건 못 옮긴다</summary>
    private FxMenu MoveMenu(TodoStore.Todo todo)
    {
        var move = new FxMenu("카테고리 옮기기");
        foreach (var category in categories)
        {
            if (category.Id == todo.CategoryId || TodoStore.IsAutoCategory(category.Id))
                continue;
            move.Sub.Items.Add(new FxMenuItem(category.Title, () => MoveTodo(todo, category)));
        }
        move.Disabled = todo.FromYuuka || move.Sub.Items.Count == 0;
        return move;
    }

    /// <summary>파일을 지켜보게 하거나 그만두는 메뉴</summary>
    private FxMenuItem WatchItem(TodoStore.Todo todo)
    {
        return new FxMenuItem(WatchText(todo), () =>
        {
            if (todo.WatchFile == null)
                PickFile(todo);
            else
            {
                todo.WatchFile = null;
                todo.WatchSeen = todo.WatchAsked = 0;
                SaveDay();
            }
            Render(null);
        });
    }

    private static string WatchText(TodoStore.Todo todo) =>
        todo.WatchFile == null ? "파일 지켜보기" : "파일 그만 지켜보기 (" + System.IO.Path.GetFileName(todo.WatchFile) + ")";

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

    /// <summary>늦은 할 일(넘어왔거나 마감을 넘긴 것)은 끝낼 때까지 진한 핑크, 나중 날에 끝낸 걸 그 전 날에서 보면 취소선</summary>
    private void MarkText(FxLabel text, TodoStore.Todo todo)
    {
        Css.Remove(text, OverdueClass, StruckClass);
        if (todo.Struck(day!.Date))
            Css.Add(text, StruckClass);
        else if (todo.Behind && !todo.Done)
            Css.Add(text, OverdueClass);
    }

    /// <summary>내용 밑 한 줄 — 마감. 유우카가 적어 준 일이면 셈이 끝나기 전엔 걸린 호감도, 끝난 뒤엔 누구 호감도가 얼마나 움직였는지</summary>
    private void MarkDue(FxLabel label, TodoStore.Todo todo)
    {
        Css.Remove(label, "liking-up", "liking-down");
        label.Visibility = todo.DueAt == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (todo.DueAt == 0)
            return;
        label.Text = "⏰ " + TodoDue.Text(todo.DueAt, DateTime.Now) + (todo.Liking == 0
            ? !todo.FromYuuka || todo.Done || todo.DoneOn != null ? "" : $" · 호감도 +{TodoDue.Gain(todo)} / -{TodoDue.Loss(todo)}"
            : " · " + (ChatProfile.Of(todo.LikingWho)?.DisplayName + " 호감도 ").TrimStart() + todo.Liking.ToString("+0;-0"));
        if (todo.Liking != 0)
            Css.Add(label, todo.Liking > 0 ? "liking-up" : "liking-down");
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
        var field = InlineField(AddPrompt);
        group.Children.Insert(1, field);
        OnKeys(field, () =>
        {
            group.Children.Remove(field);
            OnRelease();
        }, content =>
        {
            field.Clear();
            var (what, due) = TodoDue.Split(content, DateTime.Now);
            var todo = store.NewTodo(category, what);
            todo.DueAt = due;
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
        var likings = new List<Action>();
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
                if (Settle(todo) is { } liking)
                    likings.Add(liking);
                if (todo.Done && MilestoneOf(todo) is { } m)
                {
                    milestone = m;
                    praised = todo;
                }
            }
            if (changed && SaveDay())
                likings.ForEach(liking => liking());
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

    /// <summary>보이는 날을 저장한다. 못 적었으면 알려주고 false</summary>
    private bool SaveDay()
    {
        if (day == null)
            return false;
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
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowWarning("할 일을 못 적었어: " + e.Message);
            return false;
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
