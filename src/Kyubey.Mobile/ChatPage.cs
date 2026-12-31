using System.Collections.ObjectModel;
using Kyubey.Chat;
using Kyubey.Core;
using Microsoft.Maui.Controls.Shapes;

namespace Kyubey.Mobile;

/// <summary>수다 화면. 내 말은 오른쪽, 상대 말은 왼쪽</summary>
public sealed class ChatPage : ContentPage
{
    /// <summary>말풍선 하나에 그릴 것. 내용이 같으면 같은 것이라 바뀐 줄만 새로 그린다</summary>
    internal sealed record Bubble(string Id, bool Mine, string Text, string Quote, string Time, string Day, string Reaction, bool Note)
    {
        public bool HasQuote => Quote.Length > 0;
        public bool HasDay => Day.Length > 0;
        public bool HasTime => Time.Length > 0;
        public bool HasReaction => Reaction.Length > 0;
        public LayoutOptions Side => Mine ? LayoutOptions.End : LayoutOptions.Start;
        public Color Back => Mine ? App.Accent : Note ? Color.FromArgb("#fff3cc") : Colors.White;
        public Color Fore => Mine ? Colors.White : Color.FromArgb("#222222");
    }

    private readonly App app;
    private readonly ObservableCollection<Bubble> bubbles = new();
    private readonly CollectionView list;
    private readonly Label status = new() { FontSize = 12, TextColor = Color.FromArgb("#5a6480"), Margin = new Thickness(14, 4) };
    private readonly Editor input = new() { Placeholder = "말 걸기", AutoSize = EditorAutoSizeOption.TextChanges, MaximumHeightRequest = 120, TextColor = Colors.Black, PlaceholderColor = Colors.Gray };
    private PhoneChat talk;
    /// <summary>맨 아래를 보고 있는지. 키보드가 떠서 목록이 줄어도 맨 아래를 지키려고</summary>
    private bool atEnd = true;

    public ChatPage(App app)
    {
        this.app = app;
        talk = app.Talk;
        BackgroundColor = Color.FromArgb("#e6ebf7");
        SafeAreaEdges = SafeAreaEdges.All; // 키보드가 뜨면 입력칸이 그 위로 올라오게
        list = new CollectionView
        {
            ItemsSource = bubbles, ItemTemplate = new DataTemplate(Row), SelectionMode = SelectionMode.None,
            ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepLastItemInView,
        };
        list.Scrolled += (_, e) => atEnd = e.LastVisibleItemIndex >= bubbles.Count - 2;
        list.SizeChanged += (_, _) =>
        {
            if (atEnd)
                ToEnd();
        };
        var send = new Button { Text = "보내기", BackgroundColor = App.Accent, TextColor = Colors.White, VerticalOptions = LayoutOptions.End };
        send.Clicked += (_, _) =>
        {
            var text = input.Text ?? "";
            input.Text = "";
            talk.Send(text);
        };
        // 못 받은 답은 상태 줄을 누르면 다시 받는다
        var again = new TapGestureRecognizer();
        again.Tapped += (_, _) => talk.Retry();
        status.GestureRecognizers.Add(again);

        ToolbarItems.Add(new ToolbarItem("상대", null, ChoosePartner, ToolbarItemOrder.Secondary));
        ToolbarItems.Add(new ToolbarItem("연결 끊기", null, Unpair, ToolbarItemOrder.Secondary));

        var bar = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8, Padding = 8, BackgroundColor = Colors.White };
        bar.Add(input, 0);
        bar.Add(send, 1);
        var root = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) } };
        root.Add(list, 0, 0);
        root.Add(status, 0, 1);
        root.Add(bar, 0, 2);
        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        talk.Changed += Draw;
        app.Sync.StateChanged += DrawStatus;
        Draw();
        ToEnd();
    }

    protected override void OnDisappearing()
    {
        talk.Changed -= Draw;
        app.Sync.StateChanged -= DrawStatus;
        base.OnDisappearing();
    }

    private void Draw()
    {
        Title = $"{talk.Mind.Nickname}  ♥ {talk.Mind.Liking}";
        var fresh = new List<Bubble>();
        DateTime? day = null;
        var lines = talk.Shown.ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var when = Days.Local(line.At);
            // 시각은 같은 사람이 같은 분에 이어 한 말의 마지막에만
            var next = i + 1 < lines.Count ? lines[i + 1] : null;
            var last = next == null || next.Mine != line.Mine || Days.Local(next.At).ToString("yyyyMMddHHmm") != when.ToString("yyyyMMddHHmm");
            var newDay = day != when.Date;
            day = when.Date;
            fresh.Add(new Bubble(line.Id, line.Mine, line.Note && !line.Mine ? "💌 " + line.Text : line.Text, line.ReplyText ?? "", (last ? when.ToString("HH:mm") : "") + (line.Edited ? " 수정됨" : ""),
                newDay ? when.ToString("yyyy년 M월 d일") : "", (line.Heart ? "❤️" : "") + line.Reaction, line.Note));
        }
        var before = bubbles.Count;
        // 앞에서부터 같은 데까지 두고, 다른 줄만 갈아 끼운다
        for (var i = 0; i < fresh.Count; i++)
        {
            if (i >= bubbles.Count)
                bubbles.Add(fresh[i]);
            else if (bubbles[i] != fresh[i])
            {
                // 오래된 줄이 앞에서 빠졌거나 지워졌으면 그 줄만 뺀다
                while (i < bubbles.Count && bubbles[i].Id != fresh[i].Id && fresh.All(f => f.Id != bubbles[i].Id))
                    bubbles.RemoveAt(i);
                if (i >= bubbles.Count)
                    bubbles.Add(fresh[i]);
                else if (bubbles[i].Id == fresh[i].Id)
                {
                    if (bubbles[i] != fresh[i])
                        bubbles[i] = fresh[i];
                }
                else
                    bubbles.Insert(i, fresh[i]);
            }
        }
        while (bubbles.Count > fresh.Count)
            bubbles.RemoveAt(bubbles.Count - 1);
        DrawStatus();
        if (bubbles.Count > before)
            ToEnd();
    }

    private void DrawStatus() => status.Text = talk.Typing ? talk.Mind.Nickname + " 쓰는 중…"
        : talk.Trouble.Length > 0 ? "⚠ " + talk.Trouble.Split('\n')[0] + " (눌러서 다시 받기)" : app.Sync.State;

    private void ToEnd()
    {
        // 막 넣은 줄은 아직 자리가 안 잡혀서, 자리가 잡힌 뒤에 한 번 더 내린다
        foreach (var wait in new[] { 50, 400 })
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(wait), () =>
            {
                if (bubbles.Count > 0)
                    list.ScrollTo(bubbles.Count - 1, position: ScrollToPosition.End, animate: false);
            });
    }

    private static View Row()
    {
        var day = new Label { FontSize = 12, TextColor = Color.FromArgb("#5a6480"), HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 10, 0, 4) };
        day.SetBinding(Label.TextProperty, static (Bubble b) => b.Day);
        day.SetBinding(IsVisibleProperty, static (Bubble b) => b.HasDay);
        var quote = new Label { FontSize = 12, Opacity = 0.7, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
        quote.SetBinding(Label.TextProperty, static (Bubble b) => b.Quote);
        quote.SetBinding(IsVisibleProperty, static (Bubble b) => b.HasQuote);
        quote.SetBinding(Label.TextColorProperty, static (Bubble b) => b.Fore);
        var text = new Label { FontSize = 16 };
        text.SetBinding(Label.TextProperty, static (Bubble b) => b.Text);
        text.SetBinding(Label.TextColorProperty, static (Bubble b) => b.Fore);
        var balloon = new Border
        {
            StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 14 }, Padding = new Thickness(12, 8), MaximumWidthRequest = 280,
            Content = new VerticalStackLayout { Children = { quote, text } },
        };
        balloon.SetBinding(BackgroundColorProperty, static (Bubble b) => b.Back);
        balloon.SetBinding(View.HorizontalOptionsProperty, static (Bubble b) => b.Side);
        var reaction = new Label { FontSize = 13 };
        reaction.SetBinding(Label.TextProperty, static (Bubble b) => b.Reaction);
        reaction.SetBinding(IsVisibleProperty, static (Bubble b) => b.HasReaction);
        reaction.SetBinding(View.HorizontalOptionsProperty, static (Bubble b) => b.Side);
        var time = new Label { FontSize = 11, TextColor = Color.FromArgb("#7a84a0"), Margin = new Thickness(4, 0) };
        time.SetBinding(Label.TextProperty, static (Bubble b) => b.Time);
        time.SetBinding(IsVisibleProperty, static (Bubble b) => b.HasTime);
        time.SetBinding(View.HorizontalOptionsProperty, static (Bubble b) => b.Side);
        return new VerticalStackLayout { Padding = new Thickness(12, 3), Spacing = 1, Children = { day, balloon, reaction, time } };
    }

    private async void ChoosePartner()
    {
        var all = ChatProfile.Default.Series.Members;
        var picked = await DisplayActionSheetAsync("누구랑 얘기할까?", "취소", null, all.Select(p => p.DisplayName).ToArray());
        if (all.FirstOrDefault(p => p.DisplayName == picked) is not { } who || who == talk.Profile)
            return;
        talk.Changed -= Draw;
        app.Pick(who);
        talk = app.Talk;
        talk.Changed += Draw;
        bubbles.Clear();
        Draw();
    }

    private async void Unpair()
    {
        if (!await DisplayAlertAsync("연결 끊기", "이 폰에서 기록과 Gemini 키를 지울게. PC 의 기록은 그대로 남아.", "끊기", "취소"))
            return;
        try
        {
            await app.Unpair();
        }
        catch (Exception e)
        {
            await DisplayAlertAsync("연결 끊기", "다 못 지웠어: " + e.Message, "알았어");
        }
    }
}
