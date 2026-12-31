using ZXing.Net.Maui.Controls;

namespace Kyubey.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp() => MauiApp.CreateBuilder().UseMauiApp<App>().UseBarcodeReader().Build();
}
