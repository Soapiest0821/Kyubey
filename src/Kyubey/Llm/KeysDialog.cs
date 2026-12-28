using System.Windows;
using System.Windows.Input;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Llm;

/// <summary>
/// "keys" 로 뜨는 창 (Java 판 KeysDialog 그대로) — .env 의 Google(WIZ_) · BAZE(BAZE_) 키를 넣고 빼고 고치고,
/// 어느 쪽을 쓸지 고른다. 줄마다 그 키로 마지막에 던져본 결과가 불로 붙는다 (KeyHealth).
/// 키 값은 칸을 눌러 들어가기 전까진 안 보이게 둔다. Ctrl+Enter 저장 · Esc 취소.
/// </summary>
public static class KeysDialog
{
    private const double HeadingSize = 18;
    private const double LightSize = 16;
    private const double LegendSize = 13;
    private const double FullWidth = 760;
    private const int VisibleRows = 8;
    private const int FullVisibleRows = 14;

    /// <summary>창을 띄우고 닫힐 때까지 기다린다. 저장하고 닫았으면 true</summary>
    public static bool Show(Window? owner, ILlmClient llm, bool full)
    {
        var dialog = new FxStage();

        var heading = new FxLabel("Gemini 키", "notice-title") { Graphic = Emoji.View("🔑", HeadingSize) };

        var legend = new FxFlowPane(6, 2);
        var order = Hint("");
        legend.Children.Add(order);
        foreach (var (light, label) in new[] { ("🟢", "성공"), ("🟡", "서버 오류"), ("🔴", "한도 초과"), ("⚫", "못 씀"), ("⚪", "안 써봄") })
            legend.Children.Add(new FxLabel(label, "dialog-path-label") { Graphic = Emoji.View(light, LegendSize) });
        var sub = new FxVBox(2, legend, Hint("Ctrl+Enter 저장 · Esc 취소"));

        var rowsOf = new Dictionary<GeminiClient.Provider, FxVBox>();
        var mostKeys = 0;
        foreach (var provider in GeminiClient.Provider.All)
        {
            var rows = new FxVBox(6);
            var current = GeminiClient.ReadKeys(provider);
            foreach (var key in current)
                AddRow(rows, provider, key);
            if (current.Count == 0)
                AddRow(rows, provider, "");
            rowsOf[provider] = rows;
            mostKeys = Math.Max(mostKeys, current.Count);
        }

        var scroll = new FxScroll(null, "keys-scroll") { FitToWidth = true };
        scroll.MaxHeight = Math.Min(full ? FullVisibleRows : VisibleRows, Math.Max(3, mostKeys)) * 44;

        var link = new FxLabel("", "keys-link") { Graphic = Emoji.View("🔗", LegendSize), Cursor = Cursors.Hand };

        var picked = GeminiClient.CurrentProvider();
        void ShowPicked()
        {
            scroll.Content = rowsOf[picked];
            scroll.ScrollToTop();
            order.Text = "위에서부터 " + picked.Prefix + "_1, " + picked.Prefix + "_2 … 로 .env 에 적혀.";
            link.Text = picked.KeyPageLabel;
        }
        link.MouseLeftButtonUp += (_, _) => Browser.Open(picked.KeyPage);
        ShowPicked();

        var group = new FxToggleGroup();
        var picker = new FxHBox(6);
        foreach (var provider in GeminiClient.Provider.All)
        {
            var button = new FxToggleButton(provider.Label, "llm-mode") { Group = group, AllowDeselect = false };
            button.IsSelected = provider == picked;
            button.SelectedChanged += on =>
            {
                if (!on)
                    return;
                picked = provider;
                ShowPicked();
            };
            picker.Add(button);
        }

        var add = new FxButton("+ 키 추가", "dialog-button");
        add.Click += () =>
        {
            var field = AddRow(rowsOf[picked], picked, "");
            scroll.UpdateLayout();
            scroll.ScrollToEnd();
            field.Focus();
        };

        var error = new FxLabel("", "dialog-path-label") { WrapText = true, Visibility = Visibility.Collapsed };

        var saved = false;
        void Save()
        {
            try
            {
                foreach (var provider in GeminiClient.Provider.All)
                    GeminiClient.WriteKeys(provider, rowsOf[provider].Children.OfType<FrameworkElement>().Select(r => Clean(((FxTextField)r.Tag).Text)));
                GeminiClient.WriteProvider(picked);
                llm.Reload();
                saved = true;
                dialog.Close();
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                error.Text = ".env 를 못 썼어: " + ex.Message;
                error.Visibility = Visibility.Visible;
            }
        }

        var cancel = new FxButton("취소", "dialog-button");
        cancel.Click += dialog.Close;
        var ok = new FxButton("저장", "dialog-button-primary");
        ok.Click += Save;

        var buttons = new FxHBox(8, link, FxRegion.Spacer(), cancel, ok) { Alignment = Pos.CenterLeft };

        var root = Css.Add(new FxVBox(12, heading, picker, sub, scroll, add, error, buttons), "dialog-root");
        root.Padding = new Thickness(22);
        root.Width = full ? FullWidth : 520;
        if (full)
            Css.SetInline(root, "-fx-font-size: 16px;");

        dialog.Root = root;
        dialog.OnEscape = () =>
        {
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
        dialog.ContentRendered += (_, _) =>
        {
            // 비어 있는 칸이 있으면 거기로. 다 차 있으면 아무 칸에도 안 들어간다 — 들어가면 키가 드러나니까
            foreach (var row in rowsOf[picked].Children.OfType<FrameworkElement>())
            {
                if (row.Tag is FxTextField f && string.IsNullOrWhiteSpace(f.Text))
                {
                    f.Focus();
                    return;
                }
            }
            root.Focusable = true;
            root.Focus();
        };
        dialog.ShowAndWait(owner);
        return saved;
    }

    /// <summary>키 한 줄: 불 · WIZ_n · 입력칸 · 상태 · 지우기</summary>
    private static FxTextField AddRow(FxVBox rows, GeminiClient.Provider provider, string key)
    {
        var light = new FxLabel("", "keys-light");
        var name = new FxLabel("", "dialog-label") { MinWidth = 58 };
        var field = new FxTextField(key, "dialog-textfield") { PromptText = provider.KeyHint };
        FxBox.SetGrow(field, true);
        void Cover() => Css.SetPseudo(field, "masked", !field.IsKeyboardFocused);
        field.IsKeyboardFocusedChanged += (_, _) => Cover();

        var state = new FxLabel("", "dialog-path-label") { MinWidth = 104, Width = 104 };
        var remove = new FxButton("✕", "dialog-button");

        var row = new FxHBox(8, light, name, field, state, remove) { Alignment = Pos.CenterLeft, Tag = field };

        var tip = "";
        FxTooltip.Install(light, () => tip);
        void Refresh() => tip = Paint(field.Text, light, state);
        field.TextChanged += (_, _) => Refresh();
        Refresh();
        Cover();

        remove.Click += () =>
        {
            rows.Children.Remove(row);
            if (rows.Children.Count == 0)
                AddRow(rows, provider, "");
            Renumber(rows, provider);
        };

        rows.Add(row);
        Renumber(rows, provider);
        return field;
    }

    /// <summary>지우고 나면 번호가 당겨진다 — 저장했을 때 .env 에 적힐 이름 그대로</summary>
    private static void Renumber(FxVBox rows, GeminiClient.Provider provider)
    {
        var n = 1;
        foreach (var row in rows.Children.OfType<FxHBox>())
            ((FxLabel)row.Children[1]).Text = provider.Prefix + "_" + n++;
    }

    private static FxLabel Hint(string text) => new(text, "dialog-path-label");

    private static void Light(FxLabel light, string emoji)
    {
        var view = Emoji.View(emoji, LightSize);
        light.Graphic = view;
        light.Text = view == null ? emoji : "";
    }

    /// <returns>도움말 글</returns>
    private static string Paint(string text, FxLabel light, FxLabel state)
    {
        var key = Clean(text);
        var status = key.Length == 0 ? null : KeyHealth.Of(key);
        if (status == null)
        {
            Light(light, "⚪");
            state.Text = key.Length == 0 ? "" : "안 써봄";
            return "이 키로는 아직 안 물어봤어";
        }
        var ago = Ago(status.At);
        Light(light, status.State.Light());
        state.Text = status.Reason + " · " + ago;
        return status.Reason + " (" + ago + ")";
    }

    /// <summary>붙여넣다 딸려 온 공백 · 따옴표를 걷는다</summary>
    private static string Clean(string? text)
    {
        var v = text?.Trim() ?? "";
        if (v.Length >= 2 && ((v[0] == '"' && v[^1] == '"') || (v[0] == '\'' && v[^1] == '\'')))
            v = v[1..^1].Trim();
        return v;
    }

    private static string Ago(long at)
    {
        var minutes = (Core.Days.NowMs() - at) / 60_000;
        if (minutes < 1) return "방금";
        if (minutes < 60) return minutes + "분 전";
        if (minutes < 60 * 24) return minutes / 60 + "시간 전";
        return minutes / (60 * 24) + "일 전";
    }
}
