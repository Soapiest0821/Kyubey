using System.Windows;

namespace Kyubey.Fx;

/// <summary>JavaFX Pos — 상자 안에서 자식을 어디에 둘지</summary>
public enum Pos
{
    TopLeft, TopCenter, TopRight,
    CenterLeft, Center, CenterRight,
    BottomLeft, BottomCenter, BottomRight,
    BaselineLeft, BaselineCenter, BaselineRight,
}

public static class PosExtensions
{
    public static HorizontalAlignment Horizontal(this Pos pos) => pos switch
    {
        Pos.TopLeft or Pos.CenterLeft or Pos.BottomLeft or Pos.BaselineLeft => HorizontalAlignment.Left,
        Pos.TopRight or Pos.CenterRight or Pos.BottomRight or Pos.BaselineRight => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Center,
    };

    public static VerticalAlignment Vertical(this Pos pos) => pos switch
    {
        Pos.TopLeft or Pos.TopCenter or Pos.TopRight => VerticalAlignment.Top,
        Pos.BottomLeft or Pos.BottomCenter or Pos.BottomRight => VerticalAlignment.Bottom,
        _ => VerticalAlignment.Center,
    };

    /// <summary>0 = 앞쪽, 0.5 = 가운데, 1 = 뒤쪽</summary>
    public static double HFactor(this Pos pos) => pos.Horizontal() switch
    {
        HorizontalAlignment.Left => 0,
        HorizontalAlignment.Right => 1,
        _ => 0.5,
    };

    public static double VFactor(this Pos pos) => pos.Vertical() switch
    {
        VerticalAlignment.Top => 0,
        VerticalAlignment.Bottom => 1,
        _ => 0.5,
    };
}
