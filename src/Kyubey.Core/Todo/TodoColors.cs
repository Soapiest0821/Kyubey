namespace Kyubey.Todo;

/// <summary>할 일 카테고리 기본 색 (Java 판 TodoPane.DEFAULT_PALETTE)</summary>
public static class TodoColors
{
    public static readonly IReadOnlyList<string> DefaultPalette = new[] { "#7cc33f", "#f5b915", "#f27a8f", "#5aa9e6", "#a07be0", "#ff8a4c" };

    /// <summary>안 끝낸 칸 색</summary>
    public const string Undone = "#d9dde2";
}
