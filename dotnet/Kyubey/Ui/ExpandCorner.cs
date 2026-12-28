using System.Windows;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Ui;

/// <summary>
/// 판 오른쪽 위 모서리에 붙는 직각삼각형 단추 (Java 판 ExpandCorner) — 누르면 안쪽 판(목표 맵, 메모 글)을
/// 전체화면으로 펴고, 다시 누르면 접는다. 접힌 종이 귀퉁이처럼 보인다 (.expand-corner).
/// </summary>
public sealed class ExpandCorner : FxButton
{
    private const double Inset = 4;

    private readonly Action onToggle;
    private bool expanded;

    public ExpandCorner(Action onToggle) : base("", "expand-corner")
    {
        this.onToggle = onToggle;
        Focusable = false;
        Click += onToggle;
        FxTooltip.Install(this, TooltipText);
        SetExpanded(false);
        FxStack.SetAlignment(this, Pos.TopRight);
        Margin = new Thickness(0, Inset, Inset, 0);
    }

    public bool Expanded => expanded;

    /// <summary>펴진 채면 귀퉁이를 진하게 칠하고 도움말 · 메뉴 이름을 바꾼다</summary>
    public void SetExpanded(bool on)
    {
        expanded = on;
        Css.SetPseudo(this, "expanded", on);
    }

    /// <summary>Esc 로 전체화면을 푸는 건 설정(escExitsFullScreen)이 켜져 있을 때만</summary>
    private string TooltipText()
    {
        if (!expanded)
            return "전체화면 (F11)";
        return Settings.Load().EscExitsFullScreen ? "전체화면 끄기 (F11 · Esc)" : "전체화면 끄기 (F11)";
    }

    /// <summary>오른쪽 클릭 메뉴에 넣을 전체화면 켜기/끄기. 이름은 지금 펴졌는지를 따라간다</summary>
    public FxMenuItem MenuItem() => new("", onToggle) { TextFunc = () => expanded ? "전체화면 끄기" : "전체화면 (F11)" };
}
