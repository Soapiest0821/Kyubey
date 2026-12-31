using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Ui;

namespace Kyubey;

/// <summary>
/// "--selftest &lt;보고서 경로&gt;" — 창을 안 띄우고 CSS 엔진 · 데이터 읽기가 Java 판과 맞는지 훑어 보고서를 남긴다.
/// 개발할 때 확인용이다.
/// </summary>
internal static class SelfTest
{
    /// <summary>"--render &lt;png&gt; [chat|home]" — 화면 하나를 창 없이 그려 PNG 로 남긴다 (LLM 은 안 부른다)</summary>
    public static void Render(string pngPath, string what)
    {
        var settings = Settings.Load();
        StyleSheets.Load(settings);
        var height = what == "phone-qr" ? 480 : 400;
        var stage = new FxStage { Widget = true, SizeToContent = SizeToContent.Manual, Width = 600, Height = height, Left = -10000, Top = -10000, ShowActivated = false };
        stage.ApplySheet();
        var root = Css.Add(new FxBorderPane(), "widget-root");
        FrameworkElement screen = what switch
        {
            "goal" => new Goal.GoalPane(new NoLlm(), new Goal.GoalStore(Goal.GoalStore.DefaultPath), () => { }, () => { }),
            "notepad" => new Notepad.NotepadPane(new Notepad.NotepadStore(Notepad.NotepadStore.DefaultPath), () => { }),
            "phone" or "phone-qr" => Sync.PhoneDialog.Preview(new Sync.PhoneSync(Paths.JsonDir, Sync.PhoneSync.DefaultDir), what == "phone-qr"),
            _ => new Chat.ChatPane(new NoLlm(), settings.TalkingTo, new Chat.BasePrompt(Chat.BasePrompt.DefaultPath), () => { }, _ => { }),
        };
        if (screen is Chat.ChatPane chat)
            chat.ReserveRight(Settings.MascotWidth + 12, 12, Settings.MascotHeight + 32);
        root.Center = screen;
        stage.Content = root;
        stage.Show();
        // 2초 기다렸다 찍는다 — 그동안 배치가 멎지 않으면 (서로 밀고 당기는 고리) 보고서에 적힌다
        var layouts = 0;
        root.LayoutUpdated += (_, _) => layouts++;
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        var dump = new StringBuilder("layouts in 2s: " + layouts + Environment.NewLine);
        void Walk(DependencyObject d, int depth)
        {
            if (depth > 9)
                return;
            if (d is FrameworkElement fe)
                dump.Append(new string(' ', depth * 2)).Append(fe.GetType().Name).Append(' ').Append(string.Join(".", Css.Classes(fe)))
                    .Append($" actual={fe.ActualWidth:0}x{fe.ActualHeight:0} desired={fe.DesiredSize.Width:0}x{fe.DesiredSize.Height:0}" + Environment.NewLine);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                Walk(VisualTreeHelper.GetChild(d, i), depth + 1);
        }
        Walk(root, 0);
        File.WriteAllText(pngPath + ".txt", dump.ToString());
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(600, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var file = File.Create(pngPath))
            encoder.Save(file);
        stage.Close();
    }

    private sealed class NoLlm : Llm.ILlmClient
    {
        public bool IsReady => false;
        public void Reload() { }
        public string UnavailableReason => "selftest";
        public string ModelName(Llm.LlmMode mode) => "none";
        public string Ask(string prompt, Llm.LlmMode mode) => "";
        public string Ocr(byte[] png) => "";
        public string DescribeImage(byte[] jpeg) => "";
        public string ReadPdf(byte[] pdf) => "";
        public string Chat(string? persona, IReadOnlyList<Llm.LlmMessage> turns, Llm.LlmMode mode, bool readLinks = false) => "";
        public string Pick(string rule, string said) => "";
    }

    public static void Run(string reportPath)
    {
        var sb = new StringBuilder();
        void Line(string s) => sb.AppendLine(s);
        try
        {
            var settings = Settings.Load();
            StyleSheets.Load(settings);
            Line($"home: {Paths.Home}  json: {Paths.JsonDir}  assets: {Paths.Assets}");
            Line($"theme: {StyleSheets.Theme.Id}  opacity: {StyleSheets.Opacity}");
            foreach (var theme in Theme.All)
            {
                var sheet = StyleSheets.Build(theme, 1.0);
                Line($"sheet[{theme.Id}]: {sheet.Rules.Count} rules");
            }

            var stage = new FxStage();
            var root = Css.Add(new FxVBox(10), "dialog-root");
            var title = new FxLabel("제목", "notice-title");
            var primary = new FxButton("확인", "dialog-button-primary");
            var plain = new FxButton("취소", "dialog-button");
            var field = new FxTextField("", "dialog-textfield");
            root.Add(title, primary, plain, field);
            stage.Root = root;
            Css.RestyleTree(root);

            Line($"dialog-root bg: {Describe(root.Background)} radius: {root.CornerRadius} border: {Describe(root.BorderBrush)} {root.BorderThickness}");
            Line($"notice-title fg: {Describe(title.TextBlock.Foreground)} size: {title.TextBlock.FontSize} weight: {title.TextBlock.FontWeight}");
            Line($"primary bg: {Describe(primary.Background)} fg: {Describe(primary.TextBlock.Foreground)} pad: {primary.Padding} radius: {primary.CornerRadius}");
            Line($"plain bg: {Describe(plain.Background)} border: {Describe(plain.BorderBrush)} {plain.BorderThickness}");
            Line($"field bg: {Describe(field.Background)} pad: {field.Padding} radius: {Css.GetCornerRadius(field)} size: {field.FontSize}");
            Line($"font: {stage.FontFamily}");

            var derived = CssValues.Derive(Color.FromRgb(0xc9, 0xf0, 0xee), -0.18);
            Line($"derive(#c9f0ee, -18%) = {derived}");

            var copy = Path.Combine(Path.GetDirectoryName(reportPath)!, "settings.roundtrip.json");
            JsonFiles.Write(copy, settings);
            Line($"settings roundtrip -> {copy}");

            // 줄 id — 읽을 때마다 같고, 겹치지 않고, 적었다 읽어도 그대로여야 한다
            foreach (var profile in Chat.ChatProfile.All)
            {
                var lines = new Chat.ChatHistory(profile.PathOf("chat.json")).Load();
                var ids = lines.Select(l => l.Id).ToList();
                var again = new Chat.ChatHistory(profile.PathOf("chat.json")).Load().Select(l => l.Id);
                var trip = Path.Combine(Path.GetDirectoryName(reportPath)!, "chat.roundtrip.json");
                JsonFiles.Write(trip, lines);
                var back = new Chat.ChatHistory(trip).Load().Select(l => l.Id);
                var ok = ids.All(id => id.Length > 0) && ids.Distinct().Count() == ids.Count && ids.SequenceEqual(again) && ids.SequenceEqual(back);
                File.Delete(trip);
                Line($"line ids[{profile.Id}]: {lines.Count} {(ok ? "ok" : "BAD")}");
            }

            Line("sync: " + SyncTest.Run(Path.Combine(Path.GetDirectoryName(reportPath)!, "sync-test")));
            Line("phone: " + PhoneTest.Run(Path.Combine(Path.GetDirectoryName(reportPath)!, "phone-test"), new NoLlm()));

            var launcher = new Search.Launcher();
            Line($"resolve('dev'): {string.Join(" | ", launcher.Resolve("dev").Take(4).Select(r => r.Display))}");
        }
        catch (Exception e)
        {
            Line("FAILED: " + e);
        }
        File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));
    }

    private static string Describe(Brush? brush) => brush switch
    {
        null => "null",
        SolidColorBrush s => s.Color.ToString(),
        LinearGradientBrush l => "linear(" + string.Join(",", l.GradientStops.Select(g => g.Color.ToString())) + ")",
        _ => brush.GetType().Name,
    };
}
