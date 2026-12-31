using System.Text.Json.Serialization;
using Kyubey.Core;
using Kyubey.Llm;
using Kyubey.Todo;

namespace Kyubey.Chat;

/// <summary>
/// 폰에서 상대 한 명과 하는 수다 — 말을 보내면 잠깐 뜸 들였다 답을 받아 올린다. 화면은 이걸 그리기만 한다.
/// 먼저 말 걸기 · 할 일 적기 · 사진과 서류는 아직 PC 만 한다. 다 화면 스레드에서 부를 것.
/// </summary>
public sealed class PhoneChat
{
    /// <summary>답할 때 얼마나 생각할지. PC 의 설정이 QR 로 넘어와 .env 에 적힌다</summary>
    public const string ThinkingName = "CHAT_THINKING";
    /// <summary>이만큼 더 안 보내면 답을 부른다</summary>
    internal static TimeSpan Quiet = TimeSpan.FromSeconds(3);
    internal static int MsPerByte = Settings.DefaultTypingMsPerByte;

    /// <summary>답을 못 받은 내 말. 앱이 꺼졌다 켜져도 이 폰에서 보낸 것만 다시 묻게 적어 둔다 (안 맞추는 파일)</summary>
    private sealed class Waiting
    {
        [JsonPropertyName("line")] public string Line { get; set; } = "";
    }

    private readonly ILlmClient llm;
    private readonly Presence presence;
    private readonly string waitingFile;
    private CancellationTokenSource? quiet;
    /// <summary>답을 못 받은 내 마지막 말의 id. 없으면 빈 글</summary>
    private string unanswered;
    private bool folding;
    private int era;

    public ChatProfile Profile { get; }
    public ChatMind Mind { get; }

    /// <summary>상대가 답을 쓰는 중인지</summary>
    public bool Typing { get; private set; }

    /// <summary>답을 못 받은 까닭. 없으면 빈 글</summary>
    public string Trouble { get; private set; } = "";

    /// <summary>대화나 상태가 바뀌었다 — 다시 그릴 것</summary>
    public event Action? Changed;

    public PhoneChat(ILlmClient llm, ChatProfile profile, BasePrompt basePrompt)
    {
        this.llm = llm;
        Profile = profile;
        Mind = new ChatMind(profile, basePrompt) { Todos = Todos, EditsTodos = false };
        presence = new Presence(profile.PathOf("presence.json"));
        waitingFile = profile.PathOf("phone.json");
        unanswered = JsonFiles.Read<Waiting>(waitingFile)?.Line ?? "";
    }

    public IEnumerable<ChatHistory.Line> Shown => Mind.Lines.Where(l => !l.Hidden);

    private static List<TodoLine> Todos()
    {
        try
        {
            // 전날 일을 넘겨받는 건 PC 가 한다. 둘 다 하면 같은 일이 두 번 적힌다
            return new TodoStore().DayOf(TodoStore.Today()).Shown()
                .Select(t => new TodoLine(t.Id, t.Content, (t.Done ? "[x] " : "[ ] ") + t.Content, !t.Done && t.DoneOn == null)).ToList();
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException)
        {
            return new List<TodoLine>();
        }
    }

    public void Send(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return;
        var line = new ChatHistory.Line(true, text, Days.NowMs()) { CutIn = Typing };
        Add(line);
        Trouble = "";
        if (WaitWord.Is(text))
        {
            // 기다려 달라는 말엔 짧게만 대답하고, 다음 말을 보낼 때까지 조용히 있는다
            Await("");
            quiet?.Cancel();
            var acks = Profile.WaitAcks(Mind.Liking < 0);
            if (!Typing && acks.Count > 0)
                Add(new ChatHistory.Line(false, acks[Random.Shared.Next(acks.Count)], Days.NowMs()));
        }
        else
        {
            Await(line.Id);
            if (!Typing)
                AskSoon();
        }
        Changed?.Invoke();
    }

    /// <summary>못 받은 답이 있으면 다시 묻는다</summary>
    public void Retry()
    {
        if (Typing || unanswered.Length == 0 || quiet is { IsCancellationRequested: false })
            return;
        // 그새 다른 기기가 답을 받았거나 대화를 지웠다
        if (Mind.Lines.FindLast(l => !l.Hidden) is not { Mine: true })
        {
            Await("");
            return;
        }
        Trouble = "";
        Reply();
    }

    /// <summary>다른 기기에서 바뀐 기록으로 맞춘다</summary>
    public void Reread()
    {
        var talked = Mind.Lines.Count > 0;
        Mind.Reread();
        if (talked && Mind.Lines.Count == 0)
        {
            era++;
            quiet?.Cancel();
            Typing = false;
            folding = false;
            Await("");
        }
        else if (!Typing && unanswered.Length > 0 && Mind.Lines.FindLast(l => !l.Hidden) is not { Mine: true })
        {
            quiet?.Cancel();
            Await("");
            Trouble = "";
        }
        Changed?.Invoke();
    }

    /// <summary>다른 상대로 넘어갈 때 — 기다리던 답을 버린다. 못 받은 말은 다음에 열 때 다시 묻는다</summary>
    public void Close()
    {
        era++;
        quiet?.Cancel();
        Typing = false;
    }

    private void Add(ChatHistory.Line line)
    {
        Mind.Lines.Add(line);
        Mind.Store.Save(Mind.Lines);
        var seen = presence.Load();
        seen.TalkedAt = line.At;
        seen.ReadAt = Math.Max(seen.ReadAt, line.At);
        if (line.Mine)
        {
            seen.WaitingAt = 0;
            seen.WaitReadAt = 0;
            seen.IgnoredNudges = 0;
        }
        presence.Save(seen);
    }

    private void Await(string id)
    {
        if (unanswered == id)
            return;
        unanswered = id;
        JsonFiles.Write(waitingFile, new Waiting { Line = id });
    }

    private async void AskSoon()
    {
        quiet?.Cancel();
        var mine = quiet = new CancellationTokenSource();
        try
        {
            await Task.Delay(Quiet, mine.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        quiet = null;
        Reply();
    }

    private async void Reply()
    {
        if (Typing || Mind.Lines.Count == 0)
            return;
        if (!llm.IsReady)
        {
            Trouble = "Gemini 키가 없어. PC 에서 다시 연결해 줘";
            Changed?.Invoke();
            return;
        }
        var startedIn = era;
        var asked = unanswered;
        Typing = true;
        Changed?.Invoke();
        try
        {
            var mode = Env.Get(ThinkingName) == Settings.ThinkingLow ? LlmMode.Fast : LlmMode.Minimal;
            var turn = Mind.Prepare(Mind.Recent(), Days.NowMs(), false, false, false, false, false);
            var answer = await Task.Run(() => Mind.Ask(llm, turn, mode));
            if (startedIn != era)
                return;
            // 일러주지 않았어도 할 일 표시를 달아 오면 떼어 낸다
            var text = ChatTodo.Take(ChatTodo.TakeEdits(answer.Reply.Text, 0, new List<ChatTodo.Edited>()), false, new List<ChatTodo.Written>());
            var (bubbles, note) = Mind.Read(turn, answer, text, null, Days.NowMs());
            if (bubbles.Count == 0)
                throw new LlmException("빈 답이 왔어");
            for (var i = 0; i < bubbles.Count; i++)
            {
                if (i > 0)
                    await Task.Delay(System.Text.Encoding.UTF8.GetByteCount(bubbles[i]) * MsPerByte);
                if (startedIn != era)
                    return;
                Add(new ChatHistory.Line(false, bubbles[i], Days.NowMs()) { Note = note });
                // 첫 말풍선이 올라갔으면 답은 받은 것. 그새 끼어든 말이 있으면 그건 아직이다
                if (unanswered == asked)
                    Await("");
                Changed?.Invoke();
            }
            Typing = false;
            if (unanswered.Length > 0)
                AskSoon();
            else
                Fold();
        }
        catch (Exception e)
        {
            if (startedIn != era)
                return;
            System.Diagnostics.Debug.WriteLine("[phone] " + e);
            Typing = false;
            Trouble = e is LlmException ? e.Message : "답을 못 받았어: " + e.Message;
        }
        Changed?.Invoke();
    }

    /// <summary>말이 많이 쌓였으면 오래된 걸 기억으로 접는다. 안 되면 다음 답 뒤에 또 해 본다</summary>
    private async void Fold()
    {
        if (folding || Mind.NextFold() is not { } fold)
            return;
        var startedIn = era;
        folding = true;
        try
        {
            var raw = await Task.Run(() => fold.Ask(llm));
            if (startedIn == era)
                Mind.TakeFold(fold, raw);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("[phone] 접기 실패: " + e.Message);
        }
        if (startedIn == era)
            folding = false;
    }
}
