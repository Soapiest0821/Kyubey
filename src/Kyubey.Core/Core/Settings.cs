using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kyubey.Chat;
using Kyubey.Ui;

namespace Kyubey.Core;

/// <summary>
/// settings.json — Java 판 SettingsDialog 의 데이터 칸 그대로 (이름 · 순서 · 기본값까지).
///
/// 창(설정 화면)은 Ui.SettingsDialog 에 따로 있다. Java 판처럼 부를 때마다 파일을 새로 읽는다.
/// 이 판이 모르는 칸(Java 판이 나중에 붙인 것)은 <see cref="Extra"/> 에 들고 있다가 그대로 되써서, 두 판을 오가도 안 깨진다.
/// </summary>
public sealed class Settings
{
    public static string FilePath => Paths.Json("settings.json");

    /// <summary>투명도 배율 — 위젯 바탕이 0.5 (style.css .widget-root) 라, 이 값의 절반이 바탕의 불투명도다. 20% ~ 100%, 기본 90%</summary>
    public const double DefaultOpacity = 1.8;
    public const double MinOpacity = 0.4;
    public const double MaxOpacity = 2.0;
    /// <summary>그림을 세우는 키</summary>
    public const double MascotHeight = 170;
    /// <summary>기본 마도카 그림(485×367)의 가로:세로</summary>
    public const double MascotRatio = 485.0 / 367;
    /// <summary>기본 마도카 그림을 MascotHeight 로 세웠을 때의 너비</summary>
    public static readonly double MascotWidth = Math.Round(MascotHeight * MascotRatio);

    public const string HotkeyWidget = "widget";
    public const string HotkeyAurora = "aurora";

    public const string ReasonsNow = "now";

    /// <summary>Java 판 ChatPane.DEFAULT_TYPING_MS_PER_BYTE</summary>
    public const int DefaultTypingMsPerByte = 50;

    public const string ThinkingMinimal = "minimal";
    public const string ThinkingLow = "low";

    // ── 칸 (Java 판과 같은 이름 · 순서) ──

    [JsonPropertyName("myName")] public string MyName { get; set; } = "";
    [JsonPropertyName("myImage")] public string MyImage { get; set; } = "";
    [JsonPropertyName("myStatus")] public string MyStatus { get; set; } = "";
    /// <summary>내 프로필 카드 위 띠 색 (#rrggbb). 비었으면 테마 기본색</summary>
    [JsonPropertyName("myBanner")] public string MyBanner { get; set; } = "";
    /// <summary>폴더 이름으로 찾아 열 수 있게 훑어둘 뿌리 폴더들</summary>
    [JsonPropertyName("scanRoots")] public List<string> ScanRoots { get; set; } = new();
    /// <summary>오른쪽 아래에 세울 그림 — 상대(ChatProfile.Id)마다 하나</summary>
    [JsonPropertyName("mascotImages")] public Dictionary<string, string> MascotImages { get; set; } = new();
    /// <summary>옆으로 넓은 그림을 마도카 너비에 맞춰 줄일 상대들</summary>
    [JsonPropertyName("mascotFitWidth")] public List<string> MascotFitWidth { get; set; } = new();
    [JsonPropertyName("mascotHidden")] public bool MascotHidden { get; set; }
    [JsonPropertyName("reserveMascotSpace")] public bool ReserveMascotSpace { get; set; } = true;
    /// <summary>할 일 카테고리에 돌려 쓰는 색들 (커스텀). null 이면 기본 색</summary>
    [JsonPropertyName("todoPalette")] public List<string>? TodoPalette { get; set; }
    [JsonPropertyName("todoFollowTheme")] public bool TodoFollowTheme { get; set; }
    [JsonPropertyName("widgetOpacity")] public double WidgetOpacity { get; set; } = DefaultOpacity;
    [JsonPropertyName("usePretendard")] public bool UsePretendard { get; set; } = true;
    [JsonPropertyName("openFullScreen")] public bool OpenFullScreen { get; set; }
    [JsonPropertyName("hotkeyOpens")] public string HotkeyOpens { get; set; } = HotkeyWidget;
    [JsonPropertyName("auroraTodos")] public bool AuroraTodos { get; set; } = true;
    [JsonPropertyName("escExitsFullScreen")] public bool EscExitsFullScreen { get; set; } = true;
    [JsonPropertyName("widgetTheme")] public string? WidgetTheme { get; set; } = ChatProfile.Default.Theme.Id;
    [JsonPropertyName("chatPartner")] public string? ChatPartner { get; set; }
    [JsonPropertyName("displayCharacter")] public string? DisplayCharacter { get; set; }
    [JsonPropertyName("showLiking")] public bool ShowLiking { get; set; } = true;
    [JsonPropertyName("likingEmojis")] public List<string>? LikingEmojis { get; set; }
    /// <summary>호감도가 오르내린 이유를 언제 보여줄지 — ReasonsNow 면 누구든 바로, 그 밖(null)이면 파트너 것만 바로</summary>
    [JsonPropertyName("likingReasons")] public string? LikingReasons { get; set; }
    [JsonPropertyName("secretNotes")] public bool SecretNotes { get; set; } = true;
    [JsonPropertyName("noteSingleClick")] public bool NoteSingleClick { get; set; }
    [JsonPropertyName("typingDelay")] public bool TypingDelay { get; set; } = true;
    [JsonPropertyName("typingMsPerByte")] public int TypingMsPerByte { get; set; } = DefaultTypingMsPerByte;
    /// <summary>수다 상대가 답하기 전에 얼마나 생각할지 — ThinkingMinimal 또는 ThinkingLow</summary>
    [JsonPropertyName("chatThinking")] public string ChatThinking { get; set; } = ThinkingMinimal;
    /// <summary>작품(ChatSeries.Id)마다 따로 두는 파트너 기록</summary>
    [JsonPropertyName("bonds")] public Dictionary<string, Bond>? Bonds { get; set; }

    /// <summary>한 작품의 파트너 — 먼저 말을 걸고 할 일에 반응하는 한 명. Partner 가 null 이면 아직 없다</summary>
    public sealed class Bond
    {
        [JsonPropertyName("partner")] public string? Partner { get; set; }
        [JsonPropertyName("partnerSince")] public long PartnerSince { get; set; }
        [JsonPropertyName("exPartner")] public string? ExPartner { get; set; }
        [JsonPropertyName("exPartnerSince")] public long ExPartnerSince { get; set; }
        [JsonPropertyName("brokeAt")] public long BrokeAt { get; set; }
    }

    /// <summary>이 판이 모르는 칸 — 그대로 들고 있다가 되쓴다</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    // ── 읽고 쓰기 ──

    /// <summary>설정을 한 번이라도 저장했나. 안 했으면 처음 켠 것</summary>
    public static bool Exists => File.Exists(FilePath);

    public static Settings Load()
    {
        if (!File.Exists(FilePath))
            return new Settings { WidgetTheme = ChatProfile.Default.Theme.Id };
        var s = JsonFiles.Read<Settings>(FilePath);
        if (s == null)
            return new Settings();

        s.ScanRoots ??= new();
        s.MascotImages ??= new();
        s.MascotFitWidth ??= new();
        s.MyName ??= "";
        s.MyImage ??= "";
        s.MyStatus ??= "";
        s.MyBanner ??= "";
        s.HotkeyOpens ??= HotkeyWidget;
        if (s.ChatThinking != ThinkingLow)
            s.ChatThinking = ThinkingMinimal;
        s.WidgetOpacity = ClampOpacity(s.WidgetOpacity);
        if (s.TypingMsPerByte < 0)
            s.TypingMsPerByte = DefaultTypingMsPerByte;

        // 예전 파일에만 있는 칸들 — 읽어서 지금 칸으로 옮기고, 되쓸 땐 빠진다 (Java 판도 안 쓴다)
        var partnerKnown = s.Extra?.ContainsKey("partner") == true || RawHasPartner();
        if (s.TakeLegacy("mascotImage") is { ValueKind: JsonValueKind.String } legacyMascot && legacyMascot.GetString() is { } path)
            s.MascotImages.TryAdd(ChatProfile.Madoka.Id, path);
        foreach (var alias in new[] { "focusFullScreen", "startFullScreen" })
        {
            if (s.TakeLegacy(alias) is { ValueKind: JsonValueKind.True })
                s.OpenFullScreen = true;
        }
        var legacyPastel = s.TakeLegacy("pastelPartner") is { ValueKind: JsonValueKind.String } lp ? lp.GetString() : null;

        // 예전엔 테마 묶음을 색 그대로 남겼다 — 그런 색이면 위젯 테마를 따라가게 넘긴다
        if (!s.TodoFollowTheme && s.TodoPalette != null && Theme.AllTodoPalettes.Any(p => p.SequenceEqual(s.TodoPalette)))
        {
            s.TodoFollowTheme = true;
            s.TodoPalette = null;
        }
        s.TakeLegacy("chatSeries"); // 작품을 고르던 칸 — 이제 안 쓴다
        // 파트너가 작품을 안 가리고 한 명이던 때의 칸들 — 그 상대의 작품으로 옮긴다
        var old = new Bond
        {
            Partner = Text(s.TakeLegacy("partner")),
            PartnerSince = Number(s.TakeLegacy("partnerSince")),
            ExPartner = Text(s.TakeLegacy("exPartner")),
            ExPartnerSince = Number(s.TakeLegacy("exPartnerSince")),
            BrokeAt = Number(s.TakeLegacy("brokeAt")),
        };
        if (s.Bonds == null)
        {
            s.Bonds = new();
            // 파트너를 따로 고르기 전엔 테마가 상대를 정했다 — 그때 말 걸던 상대를 파트너로 이어받는다
            if (!partnerKnown)
                old.Partner = ChatProfile.ForTheme(Theme.Of(s.WidgetTheme), legacyPastel).Id;
            if ((ChatProfile.Of(old.Partner) ?? ChatProfile.Of(old.ExPartner)) is { } who)
                s.Bonds[who.Series.Id] = old;
        }
        return s;
    }

    private static string? Text(JsonElement? e) => e is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    private static long Number(JsonElement? e) => e is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var n) ? n : 0;

    /// <summary>System.Text.Json 은 null 인 partner 칸도 "있었다" 로 쳐야 해서 원문을 한 번 더 본다</summary>
    private static bool RawHasPartner()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("partner", out _);
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return false;
        }
    }

    private JsonElement? TakeLegacy(string key)
    {
        if (Extra == null || !Extra.Remove(key, out var value))
            return null;
        return value;
    }

    /// <summary>저장할 때마다 부른다 — PC 앱은 여기서 스타일을 새로 입힌다</summary>
    public static event Action<Settings>? Saved;

    public void Save()
    {
        JsonFiles.Write(FilePath, this);
        Saved?.Invoke(this);
    }

    /// <summary>손으로 고친 settings.json 에 엉뚱한 값이 있어도 정해둔 폭 안으로</summary>
    public static double ClampOpacity(double v) => double.IsNaN(v) ? DefaultOpacity : Math.Clamp(v, MinOpacity, MaxOpacity);

    /// <summary>수다 상대만 바꿔 남긴다. 파트너를 고르면 null 로</summary>
    public static void SaveChatPartner(string? id)
    {
        var s = Load();
        s.ChatPartner = id == null || id == s.MainPartner?.Id ? null : id;
        s.Save();
    }

    /// <summary>내 프로필만 바꿔 남긴다 — 프로필 카드에서 고치고 닫을 때</summary>
    public static void SaveMyProfile(string name, string image, string status, string banner)
    {
        var s = Load();
        s.MyName = name;
        s.MyImage = image;
        s.MyStatus = status;
        s.MyBanner = banner;
        s.Save();
    }

    // ── 셈 ──

    /// <summary>단축키로 오로라를 여는지</summary>
    [JsonIgnore] public bool IsHotkeyAurora => HotkeyOpens == HotkeyAurora;

    /// <summary>할 일에 실제로 칠할 색 — 테마를 따르면 위젯 색 테마의 묶음, 아니면 고른 색 (null 이면 기본)</summary>
    [JsonIgnore] public IReadOnlyList<string>? TodoColors => TodoFollowTheme ? Theme.Of(WidgetTheme).TodoPalette : TodoPalette;

    /// <summary>지금 보여주는 작품의 파트너 — 아직 없으면 null</summary>
    [JsonIgnore] public ChatProfile? MainPartner => PartnerOf(Series);

    /// <summary>그 작품의 파트너 — 아직 없으면 null</summary>
    public ChatProfile? PartnerOf(ChatSeries series) => ChatProfile.Of(BondOf(series).Partner) is { } p && p.Series == series ? p : null;

    /// <summary>그 작품의 파트너 기록. 없으면 빈 것</summary>
    public Bond BondOf(ChatSeries series) => Bonds?.GetValueOrDefault(series.Id) ?? new Bond();

    /// <summary>위젯에 보여주는 작품 — 블아로 정해져 있다</summary>
    [JsonIgnore] public ChatSeries Series => ChatSeries.BlueArchive;

    private ChatProfile? InSeries(ChatProfile? p) => p?.Series == Series ? p : null;

    /// <summary>지금 수다 화면에서 얘기하는 상대 — 목록에서 딴 상대를 골랐으면 그 상대, 아니면 파트너 (없으면 기본 상대). 보여주는 작품 안에서만</summary>
    [JsonIgnore] public ChatProfile TalkingTo => InSeries(ChatProfile.Of(ChatPartner)) ?? MainPartner ?? Series.Default;

    /// <summary>수다 화면 밖에 서는 캐릭터 — 파트너가 있으면 파트너, 없으면 설정에서 고른 캐릭터 (없으면 기본 상대)</summary>
    [JsonIgnore] public ChatProfile Displayed => MainPartner ?? InSeries(ChatProfile.Of(DisplayCharacter)) ?? Series.Default;

    /// <summary>그림으로 세울 상대 — 수다 화면에선 지금 얘기하는 상대, 밖에선 Displayed</summary>
    public ChatProfile Shown(bool inChat) => inChat ? TalkingTo : Displayed;

    /// <summary>세울 상대의 그림 파일 경로 (못 찾으면 마도카만 기본 그림, 나머지는 null)</summary>
    public string? MascotImagePath(bool inChat) => MascotImagePath(Shown(inChat), MascotImages.GetValueOrDefault(Shown(inChat).Id));

    public static string? MascotImagePath(ChatProfile profile, string? path)
    {
        if (path != null && File.Exists(path))
            return path;
        if (profile != ChatProfile.Madoka)
            return null;
        var fallback = Path.Combine(Paths.Assets, "img", "마도카.png");
        return File.Exists(fallback) ? fallback : null;
    }

    /// <summary>세울 상대의 그림을 마도카 너비에 맞춰 줄일지</summary>
    public bool MascotFitsWidth(bool inChat) => MascotFitWidth.Contains(Shown(inChat).Id);
}
