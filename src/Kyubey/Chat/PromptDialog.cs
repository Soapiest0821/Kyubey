using System.Windows;
using System.Windows.Input;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Chat;

/// <summary>
/// "채팅 프롬프트" / "대화 프롬프트" 로 뜨는 창 (Java 판 PromptDialog) — 지금 수다 상대의 이름 · 시작 멘트 · 성격문,
/// 먼저 말을 걸 때 · 못 끝낸 할 일 재촉 · 할 일 칭찬 안내문을 고쳐 쓴다.
/// 여러 줄이라 Enter 는 줄바꿈이고, 저장은 Ctrl+Enter 나 단추로, 취소는 Esc.
/// 칸마다 붙은 "기본값" 은 그 칸만 기본 문구로 되돌려놓고 저장은 안 한다.
/// </summary>
public static class PromptDialog
{
    /// <summary>창을 띄우고 닫힐 때까지 기다린다. 저장하고 닫았으면 true</summary>
    public static bool Show(Window? owner, ChatPane chat)
    {
        var dialog = new FxStage();

        var heading = new FxLabel("💬 " + chat.Nickname + " 프롬프트", "notice-title");
        // 말하는 방식(BasePrompt)은 상대와 상관없이 하나라 평소엔 숨겨둔다 — 두 번 눌러야 열린다
        var baseButton = new FxButton("기본 프롬프트", "dialog-button") { Focusable = false };
        baseButton.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
                ShowBase(dialog, chat);
        };
        var headRow = new FxHBox(8, heading, FxRegion.Spacer(), baseButton) { Alignment = Pos.CenterLeft };

        var sub = new FxLabel("이 상대한테만 먹어. 저장하면 다음 답부터 바로. {이름} 자리는 상대 이름으로 채워져 · Ctrl+Enter 저장 · Esc 취소",
            "dialog-path-label") { WrapText = true };

        var name = new FxTextField(chat.Nickname, "dialog-textfield") { PromptText = chat.Profile.DefaultName };
        var greeting = Area(chat.Mind.Greeting, 2);
        var area = Area(chat.Mind.Prompt, 9);
        var nudge = Area(chat.Mind.NudgeGuide, 7);
        var todo = Area(chat.Mind.TodoGuide, 4);
        var praise = Area(chat.Mind.PraiseGuide, 4);

        var saved = false;
        void Save()
        {
            chat.SetName(name.Text);
            chat.Mind.SetGreeting(greeting.Text);
            chat.Mind.SetPrompt(area.Text);
            chat.Mind.SetNudgeGuide(nudge.Text);
            chat.Mind.SetTodoGuide(todo.Text);
            chat.Mind.SetPraiseGuide(praise.Text);
            saved = true;
            dialog.Close();
        }

        var nameReset = new FxButton("기본값", "dialog-button");
        nameReset.Click += () => name.Text = chat.Profile.DefaultName;
        var nameBox = new FxVBox(6, new FxHBox(8, new FxLabel("이름", "dialog-path-label"), FxRegion.Spacer(), nameReset) { Alignment = Pos.CenterLeft }, name);

        var greetingBox = Section("시작 멘트", greeting, chat.Mind.DefaultGreeting, Hint("대화가 빈 상대를 처음 열 때 하는 첫마디야 · {이름} 자리는 상대 이름으로 채워져"));
        var personaBox = Section("성격문", area, chat.Mind.DefaultPersona, null);
        var nudgeBox = Section("먼저 말 걸 때 안내문", nudge, ChatMind.Nudge,
            Hint("[이름] 줄이 칸을 가른다 · [답 못 한 채 끊김] 은 [공통] 없이 홀로 가 · {상황} {지난시간} {읽은시간} 자리는 알아서 채워져"));
        var todoBox = Section("못 끝낸 할 일 재촉 안내문", todo, ChatMind.TodoNag,
            Hint("아침 6시가 지나 전날 못 끝낸 할 일이 넘어오면 하루 한 번 · {할일} 자리에 그 목록이 채워져"));
        var praiseBox = Section("할 일 끝냈을 때 칭찬 안내문", praise, ChatMind.TodoPraise,
            Hint("할 일을 절반 · 다 끝냈을 때, 다 끝낸 뒤 더 적은 걸 끝냈을 때 · {할일} 자리에 끝낸 할 일이 채워져"));

        var cancel = new FxButton("취소", "dialog-button") { IsCancel = true };
        cancel.Click += dialog.Close;
        var ok = new FxButton("저장", "dialog-button-primary");
        ok.Click += Save;
        var buttons = new FxHBox(8, cancel, ok) { Alignment = Pos.CenterRight };

        // 칸이 많아 작은 화면에선 창이 넘친다 — 칸들만 굴리고 제목 · 단추는 붙박아둔다
        var sections = new FxVBox(12, nameBox, greetingBox, personaBox, nudgeBox, todoBox, praiseBox) { Padding = new Thickness(0, 0, 6, 0) };
        var scroll = new FxScroll(sections, "keys-scroll") { FitToWidth = true, Height = 440 };

        var root = Css.Add(new FxVBox(12, headRow, sub, scroll, buttons), "dialog-root");
        root.Padding = new Thickness(22);
        root.Width = 520;

        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                Save();
            }
        };
        dialog.Root = root;
        dialog.ContentRendered += (_, _) =>
        {
            area.Focus();
            area.End();
        };
        dialog.ShowAndWait(owner);
        return saved;
    }

    /// <summary>숨겨둔 기본 프롬프트 — 말하는 방식. 상대와 상관없이 하나다</summary>
    private static void ShowBase(Window owner, ChatPane chat)
    {
        var dialog = new FxStage();
        var heading = new FxLabel("🔧 기본 프롬프트", "notice-title");
        var sub = new FxLabel("상대가 누구든 성격문 뒤에 붙는 말하는 방식이야. 말풍선 나누기가 여기에 걸려 있으니 조심해서 · Ctrl+Enter 저장 · Esc 취소",
            "dialog-path-label") { WrapText = true };
        var area = Area(chat.Mind.BasePromptText, 10);
        var box = Section("말하는 방식", area, BasePrompt.Default, null);

        void Save()
        {
            chat.Mind.SetBasePrompt(area.Text);
            dialog.Close();
        }

        var cancel = new FxButton("취소", "dialog-button") { IsCancel = true };
        cancel.Click += dialog.Close;
        var ok = new FxButton("저장", "dialog-button-primary");
        ok.Click += Save;
        var buttons = new FxHBox(8, cancel, ok) { Alignment = Pos.CenterRight };

        var root = Css.Add(new FxVBox(12, heading, sub, box, buttons), "dialog-root");
        root.Padding = new Thickness(22);
        root.Width = 500;
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                Save();
            }
        };
        dialog.Root = root;
        dialog.ContentRendered += (_, _) =>
        {
            area.Focus();
            area.End();
        };
        dialog.ShowAndWait(owner);
    }

    private static FxTextArea Area(string text, int rows) =>
        new(text, "dialog-textfield", "prompt-area") { TextWrapping = TextWrapping.Wrap, PrefRowCount = rows };

    private static FxLabel Hint(string text) => new(text, "dialog-path-label") { WrapText = true };

    /// <summary>칸 이름 + 그 칸만 되돌리는 "기본값" 단추 한 줄, 그 아래 (있으면) 안내, 그 아래 입력칸</summary>
    private static FxVBox Section(string name, FxTextArea area, string fallback, FxLabel? hint)
    {
        var reset = new FxButton("기본값", "dialog-button");
        reset.Click += () =>
        {
            area.Text = fallback;
            area.Focus();
        };
        var box = new FxVBox(6, new FxHBox(8, new FxLabel(name, "dialog-path-label"), FxRegion.Spacer(), reset) { Alignment = Pos.CenterLeft });
        if (hint != null)
            box.Add(hint);
        box.Add(area);
        return box;
    }
}
