using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Notepad;

/// <summary>
/// 기본 화면에서 ↓ 로 들어오는 간단한 메모장 (Java 판 NotepadPane 그대로).
/// 왼쪽은 지금 메모를 적는 칸, 오른쪽 마도카 그림 위 세로줄은 메모 목록. 적는 대로 저장되고 첫 줄이 이름이 된다.
/// 나가는 길은 ↑ (글 맨 앞에서) · Alt+↑ · Esc. 귀퉁이 · F11 · 오른쪽 클릭 "전체화면" 이면 적는 칸을 펴고 목록은 둥근 판으로 띄운다.
/// </summary>
public sealed class NotepadPane : FxHBox
{
    private const double Pad = 16;
    private const double MascotGap = 8;
    private const double ListMin = 150;
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(400);
    private const double FloatWidth = 200;
    private const double FloatGap = 10;
    private const double FloatTop = 28;

    private readonly NotepadStore store;
    private readonly NotepadStore.Book book;
    private readonly Action onExit;

    /// <summary>펴진 채 Esc — 전체화면을 풀지는 Main 이 설정대로 정한다. 풀었으면 true</summary>
    public Func<bool> OnEscFull { get; set; }

    private readonly FxTextArea editor = new("", "notepad-editor");
    private readonly FxListView<NotepadStore.Note> list = new("notepad-list");
    private readonly FxVBox side;
    private readonly FxHBox headerRow;
    private readonly FxLabel hint;
    private readonly FxStack editorBox;
    private readonly ExpandCorner corner;
    private readonly FloatingPanel floating = new(FloatWidth, new Thickness(0, FloatTop, FloatGap, FloatGap));
    private readonly ColumnEditor columns;
    private readonly DispatcherTimer saveLater = new() { Interval = SaveDelay };

    private NotepadStore.Note? current;
    private bool syncing;
    private bool upHeld;
    private Thickness reserved = new(20, Pad, 20, Pad);
    private bool expanded;

    /// <summary>크게 펴고 접을 때 — Main 이 그동안 마도카 그림을 치운다</summary>
    public Action<bool> OnExpand { get; set; } = _ => { };

    public NotepadPane(NotepadStore store, Action onExit) : base(10)
    {
        this.store = store;
        this.onExit = onExit;
        book = store.Load();
        corner = new ExpandCorner(() => SetExpanded(!expanded));
        columns = new ColumnEditor(editor, SetupColumn);
        OnEscFull = () =>
        {
            if (!expanded)
                return false;
            SetExpanded(false);
            return true;
        };

        Padding = reserved;

        var header = new FxLabel("📝 메모", "goal-header");
        var add = new FxButton("＋", "goal-new") { Focusable = false };
        add.Click += StartNew;
        headerRow = new FxHBox(8, header, FxRegion.Spacer(), add) { Alignment = Pos.CenterLeft };

        editor.PromptText = "생각나는 걸 적어둬 (첫 줄이 이름이 돼)";
        editor.KeyFilter += e => EditorKey(editor, e);
        editor.PreviewKeyUp += (_, e) =>
        {
            if (e.Key == Key.Up)
                upHeld = false;
        };
        editor.TextChanged += (_, _) =>
        {
            if (syncing || current == null)
                return;
            current.Text = editor.Text;
            current.Updated = Days.NowMs();
            list.Refresh();
            saveLater.Stop();
            saveLater.Start();
        };
        editor.Menu = null;
        AttachMenu(editor);
        editorBox = new FxStack(editor, corner);
        // F11 은 이 화면 어디서든
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11)
            {
                e.Handled = true;
                SetExpanded(!expanded);
            }
        };
        FxBox.SetGrow(editorBox, true);

        hint = new FxLabel("↑ (글 맨 앞에서) / Esc : 돌아가기 · Ctrl+N : 새 메모", "goal-status");

        var main = new FxVBox(8, headerRow, editorBox, hint) { MinWidth = 0 };
        FxBox.SetGrow(main, true);

        list.Placeholder = new FxLabel("메모가 없어");
        list.CellFactory = (cell, note) =>
        {
            cell.Text = note.Title();
            var menu = new FxContextMenu(new FxMenuItem("지우기", () => Delete(note)), new FxSeparatorMenuItem(), corner.MenuItem());
            cell.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                menu.ShowAtMouse(cell);
            };
            cell.MouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(FocusEditor);
        };
        list.SetAll(book.Notes);
        list.SelectionChanged += (_, _) =>
        {
            if (!syncing && list.Selected is { } picked && picked != current)
                Open(picked);
        };
        list.PreviewKeyDown += ListKey;
        FxBox.SetGrow(list, true);

        side = new FxVBox(list) { Width = ListMin, MinWidth = ListMin };

        Add(main, side);
        saveLater.Tick += (_, _) => Save();
    }

    /// <summary>지금 화면의 입력칸 — Main 이 창을 다시 띄울 때 여기로 포커스를 돌려준다</summary>
    public FxTextArea Input => editor;

    /// <summary>지금 실제로 적고 있는 칸 — 크게 펴 둔 채면 캐럿이 있는 단</summary>
    public FxTextArea TypingField => expanded ? columns.Current ?? editor : editor;

    /// <summary>마도카가 선 오른쪽 세로줄을 목록 자리로 쓴다 — 폭은 그림 폭, 세로는 그림 머리 위까지</summary>
    public void ReserveRight(double width, double height, double margin)
    {
        reserved = new Thickness(20, Pad, margin, Pad);
        if (!expanded)
            Padding = reserved;
        var w = Math.Max(ListMin, width);
        side.Width = w;
        side.MinWidth = w;
        side.MaxWidth = w;
        side.Padding = new Thickness(0, 0, 0, Math.Max(0, margin + height + MascotGap - Pad));
    }

    public bool IsExpanded => expanded;

    /// <summary>적는 칸을 화면 가득 펴거나 접는다. 펴면 머릿줄 · 도움말 · 오른쪽 세로줄을 걷고 목록을 칸 안에 띄운다</summary>
    public void SetExpanded(bool on)
    {
        if (expanded == on)
            return;
        expanded = on;
        foreach (UIElement node in new UIElement[] { headerRow, hint, side })
            node.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (on)
        {
            side.Children.Remove(list);
            floating.SetContent(list);
            floating.ResetPosition();
            editorBox.Children.Remove(editor);
            editorBox.Children.Insert(0, columns);
            editorBox.Children.Add(floating);
            System.Windows.Controls.Panel.SetZIndex(corner, 10);
            Padding = new Thickness(Pad);
        }
        else
        {
            editorBox.Children.Remove(floating);
            floating.SetContent(new FxRegion());
            editorBox.Children.Remove(columns);
            editorBox.Children.Insert(0, editor);
            if (!side.Children.Contains(list))
                side.Add(list);
            Padding = reserved;
        }
        if (current != null)
            list.ScrollIntoView(current);
        corner.SetExpanded(on);
        OnExpand(on);
        Dispatcher.BeginInvoke(FocusEditor, DispatcherPriority.Loaded);
    }

    private void FocusEditor()
    {
        if (expanded)
            columns.FocusAt(editor.SelectionStart, editor.CaretIndex);
        else
            editor.Focus();
    }

    private void SetupColumn(FxTextArea area)
    {
        area.KeyFilter += e => EditorKey(area, e);
        area.PreviewKeyUp += (_, e) =>
        {
            if (e.Key == Key.Up)
                upHeld = false;
        };
        AttachMenu(area);
    }

    /// <summary>적는 칸 오른쪽 클릭 메뉴 — 기본 메뉴를 갈아끼우는 거라 고치기 메뉴도 같이 둔다</summary>
    private void AttachMenu(FxTextArea area)
    {
        area.ContextMenuOpening += (_, e) => e.Handled = true;
        area.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            area.Focus();
            var picked = area.SelectionLength > 0;
            var menu = new FxContextMenu(
                new FxMenuItem("실행 취소", () => area.Undo()) { Disabled = !area.CanUndo },
                new FxMenuItem("잘라내기", area.Cut) { Disabled = !picked },
                new FxMenuItem("복사", area.Copy) { Disabled = !picked },
                new FxMenuItem("붙여넣기", area.Paste),
                new FxMenuItem("모두 선택", area.SelectAll),
                new FxSeparatorMenuItem(),
                corner.MenuItem());
            menu.ShowAtMouse(area);
        };
    }

    /// <summary>기본 화면에서 ↓ 로 들어올 때. 지난번에 보던 메모를 열고, 하나도 없으면 새로 하나</summary>
    public void Enter()
    {
        upHeld = false;
        var last = book.Notes.LastOrDefault(n => n.Id == book.Current) ?? book.Notes.FirstOrDefault();
        if (last != null)
            Open(last);
        else
            StartNew();
        // 캐럿은 맨 앞 — 들어오자마자 ↑ 한 번이면 도로 나가게
        Dispatcher.BeginInvoke(() =>
        {
            editor.CaretIndex = 0;
            editor.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>기본 화면으로. 비워둔 메모는 남기지 않는다</summary>
    public void Exit()
    {
        DropIfEmpty(null);
        Save();
        onExit();
    }

    // ── 키 ──

    private void EditorKey(FxTextArea area, KeyEventArgs e)
    {
        var code = e.Key == Key.System ? e.SystemKey : e.Key;
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (code == Key.Escape)
        {
            e.Handled = true;
            if (!OnEscFull())
                Exit();
            return;
        }
        // 들어올 때 누른 ↓ 의 반대. 길게 눌러 생긴 반복으로는 나가지 않는다
        if (code == Key.Up)
        {
            var repeat = upHeld || e.IsRepeat;
            upHeld = true;
            if (!repeat && (alt || area.CaretIndex == 0))
            {
                e.Handled = true;
                Exit();
                return;
            }
        }
        if (code == Key.N && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            StartNew();
        }
    }

    private void ListKey(object sender, KeyEventArgs e)
    {
        var code = e.Key == Key.System ? e.SystemKey : e.Key;
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (code == Key.Escape && OnEscFull())
            e.Handled = true;
        else if (code == Key.Escape || (code == Key.Up && alt))
        {
            e.Handled = true;
            Exit();
        }
        else if (code == Key.Enter)
        {
            e.Handled = true;
            FocusEditor();
        }
        else if (code == Key.Delete)
        {
            e.Handled = true;
            if (list.Selected is { } picked)
                Delete(picked);
        }
    }

    // ── 메모 ──

    private void Open(NotepadStore.Note note)
    {
        DropIfEmpty(note);
        current = note;
        book.Current = note.Id;
        syncing = true;
        editor.Text = note.Text;
        list.SelectedItem = note;
        list.ScrollIntoView(note);
        syncing = false;
        editor.CaretIndex = editor.Text.Length;
        Save();
    }

    /// <summary>새 메모. 지금 메모가 비어 있으면 그걸 그대로 쓴다</summary>
    private void StartNew()
    {
        if (current != null && string.IsNullOrWhiteSpace(current.Text))
        {
            FocusEditor();
            return;
        }
        var note = NotepadStore.NewNote();
        book.Notes.Insert(0, note);
        list.Items.Insert(0, note);
        Open(note);
        FocusEditor();
    }

    private void Delete(NotepadStore.Note note)
    {
        if (!string.IsNullOrWhiteSpace(note.Text)
            && Notice.Ask(Window.GetWindow(this), "\"" + note.Title() + "\" 메모를 지울까?", "지우기", "취소") != 0)
            return;
        var at = book.Notes.IndexOf(note);
        book.Notes.Remove(note);
        list.Items.Remove(note);
        if (note == current)
        {
            current = null;
            if (book.Notes.Count == 0)
                StartNew();
            else
                Open(book.Notes[Math.Min(at, book.Notes.Count - 1)]);
        }
        Save();
    }

    private void DropIfEmpty(NotepadStore.Note? next)
    {
        if (current == null || current == next || !string.IsNullOrWhiteSpace(current.Text))
            return;
        book.Notes.Remove(current);
        syncing = true;
        list.Items.Remove(current);
        syncing = false;
        current = null;
    }

    private void Save()
    {
        saveLater.Stop();
        store.Save(book);
    }
}
