using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Kyubey.Core;

namespace Kyubey.Todo;

/// <summary>
/// 할 일을 이 컴퓨터에만 적어둔다 (Java 판 TodoStore 그대로, json\todo\).
/// 카테고리는 categories.json 하나에, 할 일은 하루에 한 파일씩 (2026-10-06.json) — 지우지 않고 쌓아둔다.
/// 하루는 아침 6시에 바뀌고 (Days.Today), 날이 바뀌면 전날 못 끝낸 일을 오늘로 넘긴다 (CarryOver).
/// </summary>
public sealed partial class TodoStore
{
    public static string Dir => Paths.Json("todo");

    /// <summary>목표 맵의 말단 칸을 물어서 내린 할 일이 모이는 카테고리 id</summary>
    public const string GoalCategory = "goal";
    public const string GoalCategoryTitle = "목표";

    public static bool IsGoalCategory(string? categoryId) =>
        categoryId != null && (categoryId == GoalCategory || categoryId.StartsWith(GoalCategory + "-"));

    /// <summary>유우카가 말을 듣고 적어 준 할 일이 모이는 카테고리 id. 이름은 바꿀 수 있으니 늘 id 로 가린다</summary>
    public const string YuukaCategory = "yuuka";
    public const string YuukaCategoryTitle = "유우카";

    public static bool IsYuukaCategory(string? categoryId) => categoryId == YuukaCategory;

    /// <summary>할 일이 저절로 들어오는 카테고리 — 비면 숨기고, 손으로 옮겨 넣지 못한다</summary>
    public static bool IsAutoCategory(string? categoryId) => IsGoalCategory(categoryId) || IsYuukaCategory(categoryId);

    public sealed class Category
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("title")] public string Title { get; set; } = "";
    }

    public sealed class Todo
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("categoryId")] public string? CategoryId { get; set; }
        /// <summary>적을 때의 카테고리 이름 — 기록 볼 때 쓰려고</summary>
        [JsonPropertyName("category")] public string? Category { get; set; }
        [JsonPropertyName("content")] public string Content { get; set; } = "";
        [JsonPropertyName("done")] public bool Done { get; set; }
        /// <summary>못 끝내서 넘어온 날짜 (처음 적은 날). 비었으면 그날 적은 것</summary>
        [JsonPropertyName("overdueSince")] public string? OverdueSince { get; set; }
        /// <summary>다음 날로 넘겼는지</summary>
        [JsonPropertyName("carried")] public bool Carried { get; set; }
        /// <summary>끝낸 날 — 사본들에 다 똑같이 적는다. 비었으면 아직</summary>
        [JsonPropertyName("doneOn")] public string? DoneOn { get; set; }
        /// <summary>그날 다 끝내 칭찬받은 뒤에 적은 것</summary>
        [JsonPropertyName("late")] public bool Late { get; set; }
        [JsonPropertyName("praised")] public bool Praised { get; set; }
        [JsonPropertyName("goalId")] public string? GoalId { get; set; }
        [JsonPropertyName("goalNode")] public string? GoalNode { get; set; }
        /// <summary>고쳐지는지 지켜볼 파일. 저장이 멎으면 유우카가 다 했는지 묻는다</summary>
        [JsonPropertyName("watchFile")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? WatchFile { get; set; }
        /// <summary>그 파일의 여기까지 고친 건 이미 안다 (epoch ms)</summary>
        [JsonPropertyName("watchSeen")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long WatchSeen { get; set; }
        /// <summary>마지막으로 다 했냐고 물은 때 (epoch ms)</summary>
        [JsonPropertyName("watchAsked")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long WatchAsked { get; set; }

        /// <summary>마감 (epoch ms). 0 이면 없다</summary>
        [JsonPropertyName("dueAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long DueAt { get; set; }
        /// <summary>유우카가 정한, 마감을 지키면 오를 만큼과 넘기면 깎일 만큼. 0 이면 기본 (TodoDue.Gain · Loss 로 읽는다)</summary>
        [JsonPropertyName("gain")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Gain { get; set; }
        [JsonPropertyName("loss")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Loss { get; set; }
        /// <summary>마감을 지키거나 넘겨서 움직인 호감도. 0 이면 아직</summary>
        [JsonPropertyName("liking")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Liking { get; set; }
        /// <summary>그 호감도가 움직인 상대 id (ChatProfile.Id)</summary>
        [JsonPropertyName("likingWho")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LikingWho { get; set; }

        /// <summary>유우카가 적어 준 것 — 체크는 유우카만 한다</summary>
        [JsonIgnore] public bool FromYuuka => IsYuukaCategory(CategoryId);

        [JsonIgnore] public bool Overdue => !string.IsNullOrEmpty(OverdueSince);

        /// <summary>늦었는지 — 마감이 있으면 마감을 넘겼을 때, 없으면 전날에서 넘어왔을 때</summary>
        [JsonIgnore] public bool Behind => DueAt > 0 ? Days.NowMs() > DueAt : Overdue;

        /// <summary>date 날 기록에서 취소선 — 밀려서 나중 날에 끝낸 것</summary>
        public bool Struck(string date) => DoneOn != null && string.CompareOrdinal(date, DoneOn) < 0;

        /// <summary>date 날 기록에서 없던 것 — 그 전 날에 이미 끝낸 것</summary>
        public bool Gone(string date) => DoneOn != null && string.CompareOrdinal(date, DoneOn) > 0;

        internal Todo CopyForNextDay(string overdueSince) => new()
        {
            Id = Id, CategoryId = CategoryId, Category = Category, Content = Content,
            GoalId = GoalId, GoalNode = GoalNode, OverdueSince = overdueSince,
            WatchFile = WatchFile, WatchSeen = WatchSeen, WatchAsked = WatchAsked,
            DueAt = DueAt, Gain = Gain, Loss = Loss, Liking = Liking, LikingWho = LikingWho,
        };
    }

    public sealed class Day
    {
        [JsonPropertyName("date")] public string Date { get; set; } = "";
        [JsonPropertyName("todos")] public List<Todo> Todos { get; set; } = new();
        [JsonPropertyName("halfPraised")] public bool HalfPraised { get; set; }
        [JsonPropertyName("allPraised")] public bool AllPraised { get; set; }

        /// <summary>그날 보이는 할 일 — 그 전 날에 끝내서 없던 게 된 건 뺀다</summary>
        public List<Todo> Shown() => Todos.Where(t => !t.Gone(Date)).ToList();

        /// <summary>그날 남은 할 일 개수</summary>
        public int Left() => Todos.Count(t => !t.Done && t.DoneOn == null);

        /// <summary>그날 끝낸 할 일 개수 — 체크한 것만</summary>
        public int Finished() => Todos.Count(t => t.Done);
    }

    private static string CategoriesFile => Path.Combine(Dir, "categories.json");

    public List<Category> Categories()
    {
        if (!File.Exists(CategoriesFile))
            return new List<Category>();
        return ReadStrict<List<Category>>(CategoriesFile) ?? new List<Category>();
    }

    public void SaveCategories(List<Category> categories) => JsonFiles.Write(CategoriesFile, categories);

    public Day DayOf(DateOnly date)
    {
        var file = DayFile(date);
        var day = File.Exists(file) ? ReadStrict<Day>(file) ?? new Day() : new Day();
        day.Date = Days.Iso(date);
        day.Todos ??= new List<Todo>();
        return day;
    }

    public void SaveDay(Day day)
    {
        var file = DayFile(DateOnly.Parse(day.Date));
        // 아무것도 안 적은 날은 빈 파일을 남기지 않는다
        if (day.Todos.Count == 0)
        {
            if (File.Exists(file))
                File.Delete(file);
            return;
        }
        JsonFiles.Write(file, day);
    }

    /// <summary>깨진 파일이면 던진다 (Java 판처럼 — 빈 걸로 덮어써서 기록을 날리지 않게)</summary>
    private static T? ReadStrict<T>(string path) where T : class
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream, JsonFiles.Options);
    }

    public static DateOnly Today() => Days.Today();

    /// <summary>
    /// 오늘 전에 마지막으로 적은 날에서 못 끝낸 일을 오늘로 넘긴다. 넘긴 건 그날 기록에 carried 만 찍는다.
    /// 넘긴 게 있으면 저장까지 하고 오늘을 돌려준다. 없으면 null
    /// </summary>
    public Day? CarryOver(Day today)
    {
        var date = DateOnly.Parse(today.Date);
        if (LastDayBefore(date) is not { } previous)
            return null;
        var from = DayOf(previous);
        var moved = new List<Todo>();
        foreach (var todo in from.Todos)
        {
            if (todo.Done || todo.Carried || todo.DoneOn != null)
                continue;
            todo.Carried = true;
            moved.Add(todo.CopyForNextDay(todo.Overdue ? todo.OverdueSince! : from.Date));
        }
        if (moved.Count == 0)
            return null;
        today.Todos.InsertRange(0, moved);
        SaveDay(today);
        SaveDay(from);
        return today;
    }

    /// <summary>
    /// current 날의 todo 를 끝냈다고 (doneOn = 그날) 또는 안 끝냈다고 (null) 적는다. 사본들에도 똑같이.
    /// 다른 날 파일은 여기서 저장하고, current 는 고치기만 한다.
    /// </summary>
    public void MarkDone(Day current, Todo todo, DateOnly? doneOn)
    {
        var on = doneOn is { } d ? Days.Iso(d) : null;
        EachCopy(current, todo, (t, date) => Stamp(t, date, on));
    }

    /// <summary>todo 와 다른 날의 사본들을 똑같이 고친다. 다른 날 파일은 여기서 저장하고, current 는 고치기만 한다. change 는 사본과 그 날짜를 받는다</summary>
    public void EachCopy(Day current, Todo todo, Action<Todo, string> change)
    {
        var origin = DateOnly.Parse(todo.Overdue ? todo.OverdueSince! : current.Date);
        foreach (var t in current.Todos.Where(t => t.Id == todo.Id))
            change(t, current.Date);
        foreach (var date in DaysWritten())
        {
            if (date < origin || Days.Iso(date) == current.Date)
                continue;
            var day = DayOf(date);
            var changed = false;
            foreach (var t in day.Todos.Where(t => t.Id == todo.Id))
            {
                change(t, day.Date);
                changed = true;
            }
            if (changed)
                SaveDay(day);
        }
    }

    /// <summary>current 날의 todo 를 다음 날로 미룬다 — 빼고 다음 날 맨 위에 같은 id 로 얹는다</summary>
    public void Postpone(Day current, Todo todo)
    {
        var next = DayOf(DateOnly.Parse(current.Date).AddDays(1));
        current.Todos.RemoveAll(t => t.Id == todo.Id);
        if (next.Todos.Any(t => t.Id == todo.Id))
            return;
        next.Todos.Insert(0, todo.CopyForNextDay(todo.Overdue ? todo.OverdueSince! : current.Date));
        SaveDay(next);
    }

    private static void Stamp(Todo todo, string date, string? doneOn)
    {
        todo.DoneOn = doneOn;
        todo.Done = date == doneOn;
    }

    private DateOnly? LastDayBefore(DateOnly date)
    {
        DateOnly? latest = null;
        foreach (var day in DaysWritten())
        {
            if (day < date && (latest == null || day > latest))
                latest = day;
        }
        return latest;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}\.json$")]
    private static partial Regex DayName();

    /// <summary>할 일을 적어둔 날들 (파일 이름에서)</summary>
    public List<DateOnly> DaysWritten()
    {
        var output = new List<DateOnly>();
        if (!Directory.Exists(Dir))
            return output;
        foreach (var file in Directory.EnumerateFiles(Dir, "*.json"))
        {
            var name = Path.GetFileName(file);
            if (DayName().IsMatch(name) && DateOnly.TryParse(name[..10], out var d))
                output.Add(d);
        }
        return output;
    }

    /// <summary>목표 맵의 칸 하나를 할 일로 내릴 때 — 칸 id 와 적을 내용</summary>
    public sealed record GoalItem(string NodeId, string Content);

    /// <summary>목표 맵의 칸들을 오늘 할 일로 적는다. 오늘 이미 그 칸에서 내려온 게 있으면 건너뛴다. 넣은 개수</summary>
    public int AddGoal(string categoryId, string categoryTitle, string goalId, List<GoalItem> items)
    {
        var categories = Categories();
        var category = categories.LastOrDefault(c => c.Id == categoryId);
        if (category == null)
        {
            category = new Category { Id = categoryId, Title = categoryTitle };
            categories.Add(category);
            SaveCategories(categories);
        }
        var day = DayOf(Today());
        var added = 0;
        foreach (var item in items)
        {
            if (day.Shown().Any(t => goalId == t.GoalId && item.NodeId == t.GoalNode))
                continue;
            var todo = NewTodo(category, item.Content);
            todo.GoalId = goalId;
            todo.GoalNode = item.NodeId;
            todo.Late = day.AllPraised;
            day.Todos.Add(todo);
            added++;
        }
        if (added > 0)
            SaveDay(day);
        return added;
    }

    /// <summary>목표 맵에서 칸을 끝냈을 때, 지난 날에만 남은 그 칸 할 일을 오늘 끝낸 걸로 (되돌릴 땐 오늘 끝낸 것만 푼다)</summary>
    public bool MarkGoalPast(string goalId, List<string> nodeIds, bool done, ISet<string> skip)
    {
        var today = Today();
        var on = Days.Iso(today);
        var changed = false;
        foreach (var date in DaysWritten())
        {
            if (date >= today)
                continue;
            var day = DayOf(date);
            var dirty = false;
            foreach (var todo in day.Todos)
            {
                if (!FromGoal(todo, goalId, nodeIds) || skip.Contains(todo.Id))
                    continue;
                if (done ? todo.DoneOn != null : on != todo.DoneOn)
                    continue;
                Stamp(todo, day.Date, done ? on : null);
                dirty = true;
            }
            if (dirty)
            {
                SaveDay(day);
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>그 칸에서 내려온 할 일을 오늘과 그 뒤 날에서 지운다. 지운 개수</summary>
    public int RemoveGoal(string goalId, List<string> nodeIds)
    {
        var today = Today();
        var removed = 0;
        foreach (var date in DaysWritten())
        {
            if (date < today)
                continue;
            var day = DayOf(date);
            var n = day.Todos.RemoveAll(t => FromGoal(t, goalId, nodeIds));
            if (n > 0)
            {
                removed += n;
                SaveDay(day);
            }
        }
        return removed;
    }

    /// <summary>칸을 합쳤을 때 — 없어진 칸에서 내려온 할 일을 합쳐진 칸으로 다시 잇는다. 고친 개수</summary>
    public int RelinkGoal(string goalId, IReadOnlyDictionary<string, string> relink)
    {
        if (relink.Count == 0)
            return 0;
        var changed = 0;
        foreach (var date in DaysWritten())
        {
            var day = DayOf(date);
            var dirty = false;
            foreach (var todo in day.Todos)
            {
                if (goalId != todo.GoalId || todo.GoalNode == null || !relink.TryGetValue(todo.GoalNode, out var to))
                    continue;
                todo.GoalNode = to;
                dirty = true;
                changed++;
            }
            if (dirty)
                SaveDay(day);
        }
        return changed;
    }

    public static bool FromGoal(Todo todo, string goalId, List<string> nodeIds) =>
        goalId == todo.GoalId && todo.GoalNode != null && nodeIds.Contains(todo.GoalNode);

    public Category NewCategory(string title) => new() { Id = NewId(), Title = title };

    public Todo NewTodo(Category category, string content) => new()
    {
        Id = NewId(), CategoryId = category.Id, Category = category.Title, Content = content,
    };

    private static string DayFile(DateOnly date) => Path.Combine(Dir, Days.Iso(date) + ".json");

    private static string NewId() => Guid.NewGuid().ToString()[..8];
}
