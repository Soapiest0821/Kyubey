using System.Text.Json.Serialization;
using Kyubey.Core;

namespace Kyubey.Goal;

/// <summary>
/// 생각 정리하기(← 화면)가 적어두는 곳 (Java 판 GoalStore 그대로, goals.json).
/// 목표 하나 = 트리 하나 + 그 트리를 두고 상대랑 주고받은 짧은 말들.
/// 관계도(GRAPH)는 트리 대신 중심 칸(root) + 평평한 칸들(nodes) + 연결(links), 자리(x · y)도 남긴다.
/// </summary>
public sealed class GoalStore
{
    public static string DefaultPath => Paths.Json("goals.json");

    /// <summary>목표 쪼개기 — 맨 위 칸에서 아래로 쪼개 나가는 트리. kind 가 없으면 이거</summary>
    public const string Tree = "tree";
    /// <summary>관계도 — 중심 칸 + 아무 칸끼리나 잇는 그래프</summary>
    public const string Graph = "graph";

    public sealed class Node
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        /// <summary>끝낸 칸 — 취소선</summary>
        [JsonPropertyName("done")] public bool Done { get; set; }
        /// <summary>오늘 할 일에 넣은 적 있는지 — 📌</summary>
        [JsonPropertyName("todo")] public bool Todo { get; set; }
        /// <summary>말단으로 정한 칸 — 흰 테두리, 할 일로 내릴 수 있다</summary>
        [JsonPropertyName("leaf")] public bool Leaf { get; set; }
        [JsonPropertyName("folded")] public bool Folded { get; set; }
        /// <summary>칸 메모. 없으면 null</summary>
        [JsonPropertyName("note")] public string? Note { get; set; }
        [JsonPropertyName("children")] public List<Node> Children { get; set; } = new();
        /// <summary>관계도에서 칸 가운데 자리 (중심 칸이 0, 0). 트리 칸은 비워 둔다</summary>
        [JsonPropertyName("x")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? X { get; set; }
        [JsonPropertyName("y")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Y { get; set; }

        public Node() { }

        internal Node(string id, string title)
        {
            Id = id;
            Title = title;
        }
    }

    /// <summary>목표 화면에서 오간 말 한 줄</summary>
    public sealed class Line
    {
        [JsonPropertyName("mine")] public bool Mine { get; set; }
        [JsonPropertyName("text")] public string Text { get; set; } = "";
    }

    /// <summary>관계도의 연결 하나. 두 칸 사이엔 하나만</summary>
    public sealed class Link
    {
        public const string One = "one";
        public const string Both = "both";
        public const string None = "none";

        [JsonPropertyName("from")] public string From { get; set; } = "";
        [JsonPropertyName("to")] public string To { get; set; } = "";
        [JsonPropertyName("dir")] public string? Dir { get; set; }

        public Link() { }

        internal Link(string from, string to, string dir)
        {
            From = from;
            To = to;
            Dir = dir;
        }

        public bool Touches(string nodeId) => nodeId == From || nodeId == To;
        public bool IsOne => Dir == One;
        public bool IsBoth => Dir == Both;

        /// <summary>방향 있는 관계도에서 a 에서 b 로 건너갈 수 있는지 — 방향을 안 정한 연결은 양쪽 다</summary>
        public bool Goes(string a, string b) => IsOne ? a == From && b == To : Touches(a) && Touches(b);
    }

    public sealed class Goal
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        /// <summary>맨 위 칸이 곧 목표 이름. 늘 "n0". 관계도에선 중심 칸</summary>
        [JsonPropertyName("root")] public Node Root { get; set; } = new();
        [JsonPropertyName("log")] public List<Line> Log { get; set; } = new();
        /// <summary>마지막으로 내준 칸 번호 — 계속 올리기만 한다</summary>
        [JsonPropertyName("seq")] public int Seq { get; set; }
        [JsonPropertyName("kind")] public string? Kind { get; set; }
        /// <summary>트리를 파트너랑 같이 쪼갤지</summary>
        [JsonPropertyName("llm")] public bool Llm { get; set; } = true;
        /// <summary>관계도 연결에 방향이 있는지</summary>
        [JsonPropertyName("directed")] public bool Directed { get; set; }
        /// <summary>관계도를 루트부터 세로줄로 늘어놓아 보는지</summary>
        [JsonPropertyName("layered")] public bool Layered { get; set; }
        [JsonPropertyName("nodes")] public List<Node> Nodes { get; set; } = new();
        [JsonPropertyName("links")] public List<Link> Links { get; set; } = new();

        [JsonIgnore] public bool IsGraph => Kind == Graph;

        /// <summary>파트너한테 물어가며 쓰는 목표인지 — 관계도는 늘 손으로만</summary>
        [JsonIgnore] public bool UsesLlm => !IsGraph && Llm;

        /// <summary>관계도 칸 전부 — 중심 칸 먼저</summary>
        public List<Node> GraphNodes() => new[] { Root }.Concat(Nodes).ToList();

        public Link? LinkOf(Node a, Node b) => Links.FirstOrDefault(l => l.Touches(a.Id) && l.Touches(b.Id));

        /// <summary>a 와 b 를 잇는다 — 방향 있으면 a → b. 자기 자신이거나 이미 이어져 있으면 null</summary>
        public Link? Connect(Node a, Node b)
        {
            if (a == b || LinkOf(a, b) != null)
                return null;
            var link = new Link(a.Id, b.Id, Directed ? Link.One : Link.None);
            Links.Add(link);
            return link;
        }

        /// <summary>옛 파일 맞추기 — dir 없던 연결을 채우고, 반대로 가는 둘은 하나로 합쳐 양방향으로</summary>
        public void NormalizeLinks()
        {
            var kept = new List<Link>();
            foreach (var link in Links)
            {
                link.Dir ??= Directed ? Link.One : Link.None;
                var twin = kept.LastOrDefault(k => k.Touches(link.From) && k.Touches(link.To));
                if (twin == null)
                    kept.Add(link);
                else if (twin.IsOne && link.IsOne && twin.From == link.To)
                    twin.Dir = Link.Both;
            }
            Links.Clear();
            Links.AddRange(kept);
        }

        /// <summary>이 목표에서 새 칸 하나</summary>
        public Node NewNode(string title) => new("n" + (++Seq), title);

        public Node? Find(string? nodeId)
        {
            var found = Find(Root, nodeId);
            if (found != null || nodeId == null)
                return found;
            return Nodes.FirstOrDefault(n => n.Id == nodeId);
        }

        /// <summary>이 칸을 품은 칸. 맨 위 칸이거나 없으면 null</summary>
        public Node? ParentOf(Node child) => ParentOf(Root, child);

        private static Node? Find(Node? at, string? nodeId)
        {
            if (at == null || nodeId == null)
                return null;
            if (nodeId == at.Id)
                return at;
            foreach (var child in at.Children)
            {
                if (Find(child, nodeId) is { } found)
                    return found;
            }
            return null;
        }

        private static Node? ParentOf(Node at, Node child)
        {
            foreach (var c in at.Children)
            {
                if (c == child)
                    return at;
                if (ParentOf(c, child) is { } found)
                    return found;
            }
            return null;
        }
    }

    public sealed class Book
    {
        [JsonPropertyName("current")] public string? Current { get; set; }
        [JsonPropertyName("goals")] public List<Goal> Goals { get; set; } = new();
        /// <summary>길잡이를 "다음부터 안 보기" 한 방식들 — TREE · GRAPH</summary>
        [JsonPropertyName("guideOff")] public List<string> GuideOff { get; set; } = new();
    }

    private readonly string path;

    public GoalStore(string path) => this.path = path;

    /// <summary>파일이 없거나 깨졌으면 빈 책</summary>
    public Book Load()
    {
        var book = JsonFiles.Read<Book>(path) ?? new Book();
        book.Goals ??= new List<Goal>();
        book.GuideOff ??= new List<string>();
        foreach (var goal in book.Goals)
        {
            goal.Links ??= new List<Link>();
            goal.Nodes ??= new List<Node>();
            goal.Log ??= new List<Line>();
            goal.NormalizeLinks();
        }
        return book;
    }

    public void Save(Book book) => JsonFiles.Write(path, book);

    public static Goal NewGoal(string title) => NewGoal(title, Tree, true, false);

    /// <summary>새 목표 — kind 는 TREE · GRAPH, llm 은 트리를 파트너랑 쪼갤지, directed 는 관계도 연결에 방향이 있는지</summary>
    public static Goal NewGoal(string title, string kind, bool llm, bool directed)
    {
        var goal = new Goal
        {
            Id = Guid.NewGuid().ToString()[..8],
            Root = new Node("n0", title),
            Kind = kind,
            Llm = kind != Graph && llm,
            Directed = directed,
        };
        if (kind == Graph)
        {
            goal.Root.X = 0.0;
            goal.Root.Y = 0.0;
        }
        return goal;
    }

    public static Line NewLine(bool mine, string text) => new() { Mine = mine, Text = text };
}
