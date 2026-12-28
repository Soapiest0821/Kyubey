using System.Windows.Markup;

namespace Kyubey.Fx;

/// <summary>
/// 코드 속 XAML 글을 읽는다. 글 안의 "assembly=Kyubey" 는 지금 어셈블리 이름으로 바꿔 끼운다 —
/// makeit 브랜치처럼 exe 이름(AssemblyName)이 다르면 그대로는 타입을 못 찾고 엎어진다.
/// </summary>
public static class FxXaml
{
    private static readonly string Assembly = typeof(FxXaml).Assembly.GetName().Name!;

    public static object Parse(string xaml) => XamlReader.Parse(xaml.Replace("assembly=Kyubey", "assembly=" + Assembly));
}
