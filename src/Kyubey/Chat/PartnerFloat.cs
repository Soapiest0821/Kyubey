using System.Windows;
using System.Windows.Input;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey.Chat;

/// <summary>
/// 수다를 전체화면으로 펴면 오른쪽 위에 뜨는 둥근 판 — 수다 상대 목록과 상대마다 안 읽은 말 수 (Java 판 PartnerFloat).
/// 이름을 누르면 그 상대로 갈아탄다. 지금 상대는 칠해 두고, 파트너는 ♥. 손잡이로 끌어 옮긴다.
/// </summary>
public sealed class PartnerFloat : FloatingPanel
{
    private const double PanelWidth = 190;

    private readonly FxVBox rows = new(2);
    private readonly Action<ChatProfile> onPick;

    public PartnerFloat(Action<ChatProfile> onPick) : base(PanelWidth, new Thickness(0, 16, 16, 16), true)
    {
        this.onPick = onPick;
        SetContent(new FxVBox(4, new FxLabel("수다 상대", "float-title"), rows));
    }

    /// <summary>지금 상대 · 파트너 · 안 읽은 말을 새로 그린다</summary>
    public void Refresh(ChatPane current)
    {
        var main = Settings.Load().MainPartner;
        rows.Children.Clear();
        foreach (var profile in ChatProfile.All)
        {
            var now = profile == current.Profile;
            var name = now ? current.Nickname : profile.DisplayName;
            var label = new FxLabel(name + (profile == main ? " ♥" : ""), "partner-name") { MaxWidth = double.MaxValue };
            FxBox.SetGrow(label, true);
            var row = new FxHBox(4, label) { Alignment = Pos.CenterLeft };
            var unread = now ? current.Unread : ChatPane.UnreadOf(profile);
            if (unread > 0)
                row.Add(new FxLabel("💬 " + unread, "partner-unread"));
            Css.Add(row, "partner-row");
            if (now)
                Css.Add(row, "partner-row-current");
            row.Cursor = now ? null : Cursors.Hand;
            var picked = profile;
            row.MouseLeftButtonUp += (_, e) =>
            {
                if (now)
                    return;
                e.Handled = true;
                onPick(picked);
            };
            rows.Add(row);
        }
        Css.RestyleTree(rows);
    }
}
