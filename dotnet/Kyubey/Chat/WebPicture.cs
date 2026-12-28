using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Kyubey.Chat;

/// <summary>
/// 상대가 웹에서 사진 한 장을 가져와 보내는 길 (Java 판 WebPicture 그대로).
/// 내 말이 정규식(Ask)에 걸린 턴에만 성격문에 안내(Guide)를 붙이고, 상대는 답 끝에 [[사진:영어 검색어|한글 설명]] 을 단다.
/// 사진은 위키미디어 공용에서, 마마마 캐릭터 그림은 [[그림:태그|설명]] 으로 받아 세이프부루에서 찾는다 —
/// 전 연령(general) 말고는 절대 안 보낸다 (검색 조건과 응답 양쪽에서 코드로 막는다).
/// </summary>
public static partial class WebPicture
{
    /// <param name="Search">찾을 때 쓴 조건 — "사진 다시 가져오기" 가 쓴다</param>
    public sealed record Found(string Path, string Caption, string Search);

    /// <param name="Missed">찾으려다 못 찾았는지</param>
    public sealed record Reply(string? Text, Found? Picture, bool Missed);

    public const string Missed = "(사진을 못 찾았어)";

    private const string Gap = "[^!?\\n]{0,12}?";
    private const string Noun = "(?:사진|이미지|그림|움짤|짤방?|셀카|셀피|프사|실물|얼굴|생김새|[가-힣]{0,3}샷|pics?|photo)";
    private const string Please = "(?:줘|줭|주라|주셈|주삼|주쇼|주세요|줄래|주면|주실|주지|달라|봐|와|조|죠)";
    private const string Give = "(?:(?:보내|보여|올려|찾아|구해|가져|갖다|띄워|던져|풀어|찍어)\\s*(?:다\\s*)?" + Please
        + "|달라|내놔|내놓|보자|볼래|볼까|보고\\s*싶|보구\\s*싶|구경)";
    private const string Took = "(?:찍|(?:가져|갖고|구해|챙겨)\\s*[왔왓온]|보[냈냇]|어[딨딧]|어디\\s*[있잇])";
    private const string Near = "(?:\\s|을|를|은|는|이나|도|만|좀|더|하나|한\\s*장|몇\\s*장)*"
        + "(?:줘|줭|주라|주셈|주삼|주쇼|주세요|줄래|ㄱ+|없어|없엉|없냐|없음|업냐|있어\\?|있냐|있음|잇어|잇엉|잇냐|잇음)";

    private static readonly Regex Ask = new(
        Noun + Gap + Give
        + "|" + Noun + Gap + Took
        + "|" + Noun + "\\s*(?:만|이나|이라도|라도)\\s*보고"
        + "|" + Noun + Near
        + "|" + Noun + "\\s*(?:은|는)?\\s*(?:좀|\\?+)\\s*$"
        + "|" + Give + "[^!?\\n]{0,10}?" + Noun
        + "|(?:보여|보내)\\s*" + Please
        + "|(?:어떻게|어케|어캐|얼마나)[^!?\\n]{0,6}?생[겼겻기긴]"
        + "|생[겼겻][^!?\\n]{0,8}?(?:보자|볼래|보여|봐)",
        RegexOptions.IgnoreCase);

    [GeneratedRegex("사진|사쥔|이미지|그림|움짤|짤방?|셀카|셀피|프사|얼빡샷|인증샷|pics?|photo", RegexOptions.IgnoreCase)]
    private static partial Regex PictureTalk();

    private static readonly Regex Begging = new(
        "(?:올려|찾아|구해|가져|갖다|띄워|던져)\\s*(?:다\\s*)?" + Please
        + "|내놔|내놓|달라|부탁|제발|플리즈|plz|pls"
        + "|(?:(?<![가-힣])|(?<=[더좀]))(?:줘|줭|주라|주셈|주삼|주쇼|주세요|줄래|줄\\s*수)"
        + "|안\\s*줄|주면\\s*안|(?:하나|한\\s*장)\\s*더|더\\s*(?:있|잇|없)",
        RegexOptions.IgnoreCase);

    [GeneratedRegex(@"\[\[\s*(사진|그림)\s*[:：]\s*([^\]|｜]*?)\s*(?:[|｜]\s*([^\]]*?)\s*)?\]\]")]
    private static partial Regex Mark();

    private const string Guide = """

        [사진 보내기]
        사진을 달라는 말이면("셀카 찍었어?"도) 답 끝에 표시 하나를 달아. 없으면 사진이 안 가. 장난이나 사진 얘기뿐이면 달지 마.
        - 실물: [[사진:영어 2~5단어|한글 설명]] 맨 앞은 대상 명사. 예: capybara swimming water
        - 너(셀카 포함), 마마마 캐릭터: [[그림:태그|한글 설명]] 맨 앞은 캐릭터 태그. 얼굴이면 portrait 추가. 예: {나} portrait
          태그: kaname_madoka akemi_homura tomoe_mami miki_sayaka sakura_kyouko kyubey
        - "더 줘"는 앞 사진과 비슷한 걸로. 다른 작품이나 야한 그림은 표시 없이 네 말투로 넘겨. 앱, 검색, 만화 얘기는 꺼내지 마.

        """;

    [GeneratedRegex(@"(?<!\[)\[\s*(?:내가\s+)?사진[^\[\]\n:：]*(?:[:：]\s*([^\[\]\n]*?))?\s*\](?!\])")]
    private static partial Regex Fake();

    private const string Api = "https://commons.wikimedia.org/w/api.php?action=query&format=json"
        + "&generator=search&gsrnamespace=6&gsrlimit=10&prop=imageinfo&iiprop=url%7Csize&iiurlwidth=1024&gsrsearch=";

    private const string Avoid = " filemime:image/jpeg"
        + " -nude -naked -nudity -erotic -sex -genitalia -penis -vagina"
        + " -corpse -autopsy -surgery -wound -skeleton -taxidermy -specimen -dissection -anatomy"
        + " -diagram -map -logo -chart -scan";

    private const string ArtApi = "https://safebooru.org/index.php?page=dapi&s=post&q=index&json=1&limit=40&tags=";

    /// <summary>Java 판 Set.of 는 순서가 없다 — 검색 조건에 붙는 차례만 다를 뿐 뜻은 같다</summary>
    private static readonly HashSet<string> ArtBlock = new()
    {
        "swimsuit", "bikini", "underwear", "panties", "bra", "lingerie", "nude", "naked", "topless", "bottomless",
        "cleavage", "breasts", "large_breasts", "ass", "pantyshot", "upskirt", "skirt_lift", "bathing", "bath", "onsen",
        "towel", "bandaid", "blood", "guro", "injury", "death",
        "photo_(medium)", "photo_background", "comic", "4koma", "sprite", "sprite_sheet", "pixel_art", "chart",
        "character_sheet", "reference_sheet", "collage", "crossover", "multiple_crossover", "meme", "text_focus",
        "speech_bubble", "english_text", "translated", "shop", "figure", "toy_packaging", "parody", "cosplay",
        "no_humans", "food_focus", "object_focus",
    };

    private static readonly Dictionary<string, string> Hair = new()
    {
        ["kaname_madoka"] = "pink_hair",
        ["tomoe_mami"] = "blonde_hair",
        ["miki_sayaka"] = "blue_hair",
        ["akemi_homura"] = "black_hair",
    };

    private static readonly HashSet<string> Others = new() { "sakura_kyouko", "kyubey" };

    private const string Work = "mahou_shoujo_madoka_magica";
    private const int MaxTags = 3;
    private const int ArtPool = 15;
    private const int MinArtWidth = 500;
    private const double MaxRatio = 2.5;
    private const string Agent = "Kyubey/1.0 (desktop chat widget)";
    private const int MinWidth = 640;
    private const int MaxBytes = 8 * 1024 * 1024;
    private const int Loosen = 4;
    private const int Tries = 3;
    private const int MaxCaption = 80;

    private static readonly HttpClient http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AllowAutoRedirect = true,
    })
    { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>사진을 달라는 말인지. 최근 대화가 사진 얘기 중이면 "보내줘.." 처럼 사진 말이 없는 말도 친다</summary>
    public static bool Asked(string text, string recent) =>
        Ask.IsMatch(text) || (Begging.IsMatch(text) && PictureTalk().IsMatch(recent));

    /// <summary>사진을 달라고 한 턴이면 성격문에 안내를 붙인다</summary>
    public static string WithGuide(string persona, bool asked, ChatProfile who) =>
        asked ? persona.TrimEnd() + "\n" + Guide.Replace("{나}", CharacterTag(who)) : persona;

    private static string CharacterTag(ChatProfile who) =>
        who == ChatProfile.Madoka ? "kaname_madoka" : who == ChatProfile.Mami ? "tomoe_mami" : who == ChatProfile.Sayaka ? "miki_sayaka" : "akemi_homura";

    /// <summary>사진을 보낸 척 글자만 적은 답인지</summary>
    public static bool Faked(string? raw) => raw != null && Fake().IsMatch(raw);

    /// <summary>답에서 사진 표시를 떼고, 달라고 한 턴이면 사진을 찾아 저장한다. 네트워크를 탄다 (UI 스레드 말고)</summary>
    public static Reply Resolve(string? raw, bool asked, string dir, ISet<string> sent, ChatProfile who)
    {
        if (raw == null)
            return new Reply(null, null, false);
        var m = Mark().Match(raw);
        var fake = Fake().Match(raw);
        if (!m.Success && !fake.Success)
            return new Reply(raw, null, false);

        var art = !m.Success || m.Groups[1].Value == "그림";
        var query = !m.Success ? CharacterTag(who) : art ? SafeTags(m.Groups[2].Value) : m.Groups[2].Value.Trim();
        var said = m.Success ? (m.Groups[3].Success ? m.Groups[3].Value : null) : (fake.Groups[1].Success ? fake.Groups[1].Value : null);
        var caption = said?.Trim() ?? "";
        var text = Fake().Replace(Mark().Replace(raw, ""), "");
        if (art && query.Length == 0)
            query = CharacterTag(who);
        if (!asked || query.Length == 0)
            return new Reply(text, null, false);
        if (caption.Length == 0)
            caption = query;
        if (caption.Length > MaxCaption)
            caption = caption[..MaxCaption];
        try
        {
            var search = (art ? ArtMark : PhotoMark) + query;
            System.Diagnostics.Debug.WriteLine("[chat] 사진 찾기: " + search);
            var path = Find(query, art, dir, sent, who);
            return path == null ? new Reply(text, null, true) : new Reply(text, new Found(path, caption, search), false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException or System.Text.Json.JsonException)
        {
            System.Diagnostics.Debug.WriteLine("[chat] 사진 찾기 실패: " + e.Message);
        }
        return new Reply(text, null, true);
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_()'.!-]*$")]
    private static partial Regex TagShape();

    /// <summary>모델이 적은 태그에서 평범한 태그만 남긴다 — 콜론이 든 말과 - 로 시작하는 말은 태그로 치지 않는다</summary>
    public static string SafeTags(string raw)
    {
        var tags = new List<string>();
        foreach (var tag in raw.ToLowerInvariant().Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (TagShape().IsMatch(tag) && !ArtBlock.Contains(tag) && tags.Count < MaxTags)
                tags.Add(tag);
        }
        return string.Join(" ", tags);
    }

    private const string ArtMark = "그림:";
    private const string PhotoMark = "사진:";

    /// <summary>같은 조건으로 다른 사진을 찾는다. 조건이 없던 사진은 이 상대 그림으로. 없으면 null</summary>
    public static string? Refetch(string? search, ChatProfile who, string dir, ISet<string> sent)
    {
        if (string.IsNullOrWhiteSpace(search))
            return Find(CharacterTag(who), true, dir, sent, who);
        var art = search.StartsWith(ArtMark);
        return Find(search[ArtMark.Length..], art, dir, sent, who);
    }

    private const string AvatarSkip = " -sketch -traditional_media -monochrome -greyscale -lineart -from_behind -profile";

    /// <summary>프로필 사진으로 쓸 이 상대의 얼굴 그림 한 장. 없으면 null</summary>
    public static string? Avatar(ChatProfile who, string dir, ISet<string> sent) =>
        Find(CharacterTag(who) + " portrait" + AvatarSkip, true, dir, sent, who);

    private static string? Find(string query, bool art, string dir, ISet<string> sent, ChatProfile who)
    {
        var words = query;
        for (var round = 0; round <= Loosen; round++)
        {
            var found = art ? SearchArt(words, sent, who) : Search(words, sent);
            foreach (var candidate in found.Take(Tries))
            {
                var path = Save(candidate, dir);
                if (path != null)
                {
                    sent.Add(candidate.Url);
                    return path;
                }
            }
            var space = words.LastIndexOf(' ');
            if (space < 0)
                break;
            words = words[..space].Trim();
        }
        return null;
    }

    private sealed record Candidate(string Url, int Score, int Order);

    private static string Get(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", Agent);
        using var response = http.Send(request);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new IOException("응답 " + (int)response.StatusCode);
        using var reader = new StreamReader(response.Content.ReadAsStream());
        return reader.ReadToEnd();
    }

    private static List<Candidate> Search(string words, ISet<string> sent)
    {
        var body = Get(Api + Uri.EscapeDataString("intitle:" + words + Avoid));
        var output = new List<Candidate>();
        if (JsonNode.Parse(body)?["query"]?["pages"] is JsonObject pages)
        {
            foreach (var (_, page) in pages)
            {
                var info = page?["imageinfo"]?[0];
                var image = info?["thumburl"]?.ToString() ?? "";
                var width = info?["width"]?.GetValue<int>() ?? 0;
                if (image.Length == 0 || width < MinWidth || sent.Contains(image))
                    continue;
                var index = page?["index"]?.GetValue<int>() ?? 0;
                output.Add(new Candidate(image, Score(page?["title"]?.ToString() ?? "", words), index));
            }
        }
        return output.OrderByDescending(c => c.Score).ThenBy(c => c.Order).ToList();
    }

    private static List<Candidate> SearchArt(string tags, ISet<string> sent, ChatProfile who)
    {
        var search = new System.Text.StringBuilder(ArtSearch(tags, who)).Append(" rating:general sort:score:desc");
        foreach (var tag in ArtBlock)
            search.Append(" -").Append(tag);
        var body = Get(ArtApi + Uri.EscapeDataString(search.ToString()));
        if (string.IsNullOrWhiteSpace(body))
            return new List<Candidate>();
        var output = new List<Candidate>();
        if (JsonNode.Parse(body) is JsonArray posts)
        {
            foreach (var post in posts)
            {
                if (post == null)
                    continue;
                var sample = post["sample"] is JsonValue sv && (sv.TryGetValue(out bool b) ? b : sv.ToString() == "true");
                var image = post[sample ? "sample_url" : "file_url"]?.ToString() ?? "";
                if (image.Length == 0 || sent.Contains(image) || !Usable(post))
                    continue;
                output.Add(new Candidate(image, 0, output.Count));
            }
        }
        // 점수 높은 것 ArtPool 장 안에서 섞는다
        var pool = Math.Min(ArtPool, output.Count);
        var head = output.Take(pool).OrderBy(_ => Random.Shared.Next()).ToList();
        return head.Concat(output.Skip(pool)).ToList();
    }

    /// <summary>모델이 적은 태그를 실제 검색 조건으로 넓힌다 — 한 명이면 혼자 · 머리색까지, 작품 태그는 늘</summary>
    public static string ArtSearch(string tags, ChatProfile who)
    {
        var words = tags.Split(' ').ToList();
        var cast = words.Count(w => Hair.ContainsKey(w) || Others.Contains(w));
        if (cast == 0)
        {
            words.Insert(0, CharacterTag(who));
            cast = 1;
        }
        words.Insert(1, Work);
        if (cast > 1)
            return string.Join(" ", words);
        if (!words.Contains("solo"))
            words.Add("solo");
        var hair = words.Select(w => Hair.GetValueOrDefault(w)).FirstOrDefault(h => h != null);
        if (hair != null)
            words.Add(hair);
        if (words.Contains("portrait"))
            words.Add("looking_at_viewer");
        return string.Join(" ", words);
    }

    [GeneratedRegex(@"\.(jpe?g|png)(\?.*)?$")]
    private static partial Regex ImageFile();

    private static bool Usable(JsonNode post)
    {
        if (!string.Equals(post["rating"]?.ToString() ?? "", "general", StringComparison.OrdinalIgnoreCase))
            return false;
        var tags = (post["tags"]?.ToString() ?? "").Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (!tags.Contains(Work))
            return false;
        if (tags.Any(t => ArtBlock.Contains(t) || t.EndsWith("_(meme)")))
            return false;
        if (!ImageFile().IsMatch((post["file_url"]?.ToString() ?? "").ToLowerInvariant()))
            return false;
        var width = Number(post["width"]);
        var height = Number(post["height"]);
        return width >= MinArtWidth && height > 0 && Math.Max(width / height, height / width) <= MaxRatio;
    }

    private static double Number(JsonNode? node) =>
        node is JsonValue v && (v.TryGetValue(out double d) || double.TryParse(v.ToString(), out d)) ? d : 0;

    private static int Score(string title, string words)
    {
        var lower = title.ToLowerInvariant();
        return words.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Length >= 3 && lower.Contains(w));
    }

    private static string? Save(Candidate candidate, string dir)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, candidate.Url);
            request.Headers.TryAddWithoutValidation("User-Agent", Agent);
            using var response = http.Send(request);
            if (response.StatusCode != HttpStatusCode.OK)
                return null;
            using var stream = response.Content.ReadAsStream();
            using var memory = new MemoryStream();
            var buffer = new byte[81920];
            int n;
            while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                memory.Write(buffer, 0, n);
                if (memory.Length > MaxBytes)
                    return null;
            }
            var image = System.Windows.Application.Current.Dispatcher.Invoke(() => ChatImage.Load(memory.ToArray()));
            return image == null ? null : System.Windows.Application.Current.Dispatcher.Invoke(() => ChatImage.Save(image, dir));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("[chat] 사진 받기 실패: " + e.Message);
            return null;
        }
    }
}
