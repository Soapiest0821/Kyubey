using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace Kyubey.Mobile;

/// <summary>처음 켰을 때 — PC 의 "폰 연결" 창에 뜬 QR 을 찍는다</summary>
public sealed class PairPage : ContentPage
{
    private readonly App app;
    private readonly Label status = new() { HorizontalTextAlignment = TextAlignment.Center, TextColor = Colors.Firebrick };
    private readonly Border frame = new() { HeightRequest = 280, WidthRequest = 280, HorizontalOptions = LayoutOptions.Center, IsVisible = false, StrokeThickness = 0 };
    private readonly Button scan = new() { Text = "QR 찍기", BackgroundColor = App.Accent, TextColor = Colors.White };
    private readonly Entry link = new() { Placeholder = "또는 연결 주소 붙여넣기 (kyubey://…)", FontSize = 14, IsPassword = true };
    private bool busy;

    public PairPage(App app)
    {
        this.app = app;
        Title = "PC 와 연결";
        BackgroundColor = Colors.White;
        SafeAreaEdges = SafeAreaEdges.All;
        scan.Clicked += async (_, _) => await Scan();
        link.Completed += (_, _) => Pair(link.Text ?? "");
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24, Spacing = 16,
                Children =
                {
                    Text("PC 위젯에서 '폰 연결' 을 치고 QR 을 띄운 다음, 아래 단추를 눌러 찍어 줘."),
                    frame, scan, status, link,
                    Text("연결하면 대화 · 호감도 · 기억 · 할 일과 Gemini 키가 이 폰으로 와. PC 가 꺼져 있어도 답을 받을 수 있어."),
                },
            },
        };
    }

    private static Label Text(string text) => new() { Text = text, TextColor = Color.FromArgb("#444444"), FontSize = 15 };

    private async Task Scan()
    {
        status.Text = "";
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
        {
            status.Text = "카메라를 못 써서 QR 을 못 찍어. 폰 설정에서 카메라 권한을 켜 줘";
            return;
        }
        var camera = new CameraBarcodeReaderView
        {
            Options = new BarcodeReaderOptions { Formats = BarcodeFormat.QrCode, AutoRotate = true },
        };
        camera.BarcodesDetected += (_, e) =>
        {
            if (e.Results.FirstOrDefault()?.Value is { } text)
                Dispatcher.Dispatch(() => Pair(text));
        };
        frame.Content = camera;
        frame.IsVisible = true;
        scan.IsVisible = false;
    }

    private void StopCamera()
    {
        if (frame.Content is CameraBarcodeReaderView camera)
            camera.IsDetecting = false;
        frame.Content = null;
        frame.IsVisible = false;
        scan.IsVisible = true;
    }

    private async void Pair(string text)
    {
        if (busy)
            return;
        busy = true;
        StopCamera();
        link.Unfocus();
        status.Text = "연결하는 중…";
        try
        {
            await app.Pair(text.Trim());
        }
        catch (Exception e)
        {
            status.Text = e.Message;
        }
        busy = false;
    }

    protected override void OnDisappearing()
    {
        StopCamera();
        base.OnDisappearing();
    }
}
