using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Kyubey.Chat;

/// <summary>
/// 상대가 웹에서 사진 한 장을 가져와 보내는 길 (Java 판 WebPicture 그대로).
/// 내 말이 정규식(Ask)에 걸린 턴에만 성격문에 안내(Guide)를 붙이고, 상대는 답 끝에 [[사진:영어 검색어|한글 설명]] 을 단다.
/// 사진은 위키미디어 공용에서, 상대 작품 캐릭터 그림은 [[그림:태그|설명]] 으로 받아 세이프부루에서 찾는다 —
/// 전 연령(general) 말고는 절대 안 보낸다 (검색 조건과 응답 양쪽에서 코드로 막는다).
/// </summary>
public static partial class WebPicture
{
    /// <param name="Search">찾을 때 쓴 조건 — "사진 다시 가져오기" 가 쓴다</param>
    /// <param name="Source">그림이 원래 올라온 웹 페이지 — "원본 보기" 가 연다</param>
    public sealed record Found(string Path, string Caption, string Search, string? Source);

    /// <summary>받아서 저장한 사진과 그 출처</summary>
    public sealed record Fetched(string Path, string? Source);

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
        - 너(셀카 포함), {작품} 캐릭터: [[그림:태그|한글 설명]] 맨 앞은 캐릭터 태그. 얼굴이면 portrait 추가. 예: {나} portrait
          태그: {태그}
        - "더 줘"는 앞 사진과 비슷한 걸로. 다른 작품이나 야한 그림은 표시 없이 네 말투로 넘겨. 앱, 검색, 만화 얘기는 꺼내지 마.

        """;

    [GeneratedRegex(@"(?<!\[)\[\s*(?:내가\s+)?사진[^\[\]\n:：]*(?:[:：]\s*([^\[\]\n]*?))?\s*\](?!\])")]
    private static partial Regex Fake();

    private const string Api = "https://commons.wikimedia.org/w/api.php?action=query&format=json"
        + "&generator=search&gsrnamespace=6&gsrlimit=10&gsroffset={0}&prop=imageinfo&iiprop=url%7Csize&iiurlwidth=1024&gsrsearch=";

    private const string Avoid = " filemime:image/jpeg"
        + " -nude -naked -nudity -erotic -sex -genitalia -penis -vagina"
        + " -corpse -autopsy -surgery -wound -skeleton -taxidermy -specimen -dissection -anatomy"
        + " -diagram -map -logo -chart -scan";

    private const string ArtApi = "https://safebooru.org/index.php?page=dapi&s=post&q=index&json=1&limit=40&pid={0}&tags=";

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

    private static readonly Dictionary<string, string> Hair = ChatProfile.All.ToDictionary(p => p.Tag, p => p.Hair);

    /// <summary>수다 상대는 아니지만 그림은 보내줄 수 있는 마마마 캐릭터</summary>
    private static readonly HashSet<string> Others = new() { "sakura_kyouko", "kyubey" };
    /// <summary>한 번에 받는 검색 결과 수 — Api 의 gsrlimit, ArtApi 의 limit 과 같다</summary>
    private const int PhotoPage = 10;
    private const int ArtPageSize = 40;
    private const int MaxPages = 10;
    private const int MaxTags = 3;
    private const int ArtPool = 15;
    private const int MinArtWidth = 500;
    private const double MaxRatio = 2.5;
    private const string Agent = AppInfo.UserAgent;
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
        asked ? persona.TrimEnd() + "\n" + Guide.Replace("{나}", who.Tag).Replace("{작품}", who.Series.Label)
            .Replace("{태그}", string.Join(" ", CastTags(who.Series))) : persona;

    private static IEnumerable<string> CastTags(ChatSeries series) =>
        series.Members.Select(p => p.Tag).Concat(series == ChatSeries.Madoka ? Others : Enumerable.Empty<string>());

    /// <summary>사진을 보낸 척 글자만 적은 답인지</summary>
    public static bool Faked(string? raw) => raw != null && Fake().IsMatch(raw);

    /// <summary>답에서 사진 표시를 떼고, 달라고 한 턴이면 사진을 찾아 저장한다. 네트워크를 탄다 (UI 스레드 말고)</summary>
    public static Reply Resolve(string? raw, bool asked, string dir, ChatProfile who)
    {
        if (raw == null)
            return new Reply(null, null, false);
        var m = Mark().Match(raw);
        var fake = Fake().Match(raw);
        if (!m.Success && !fake.Success)
            return new Reply(raw, null, false);

        var art = !m.Success || m.Groups[1].Value == "그림";
        var query = !m.Success ? who.Tag : art ? SafeTags(m.Groups[2].Value) : m.Groups[2].Value.Trim();
        var said = m.Success ? (m.Groups[3].Success ? m.Groups[3].Value : null) : (fake.Groups[1].Success ? fake.Groups[1].Value : null);
        var caption = said?.Trim() ?? "";
        var text = Fake().Replace(Mark().Replace(raw, ""), "");
        if (art && query.Length == 0)
            query = who.Tag;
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
            var got = Find(query, art, dir, who);
            return got == null ? new Reply(text, null, true) : new Reply(text, new Found(got.Path, caption, search, got.Source), false);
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
    public static Fetched? Refetch(string? search, ChatProfile who, string dir)
    {
        if (string.IsNullOrWhiteSpace(search))
            return Find(who.Tag, true, dir, who);
        var art = search.StartsWith(ArtMark);
        return Find(search[ArtMark.Length..], art, dir, who);
    }

    private const string AvatarSkip = " -sketch -traditional_media -monochrome -greyscale -lineart -from_behind -profile";

    /// <summary>프로필 사진으로 쓸 이 상대의 얼굴 그림 한 장. 없으면 null</summary>
    public static string? Avatar(ChatProfile who, string dir) =>
        Find(who.Tag + " portrait" + AvatarSkip, true, dir, who)?.Path;

    /// <summary>한 번도 안 받은 그림(PictureLog) 한 장을 찾아 받는다. 받은 그림은 바로 목록에 적는다</summary>
    private static Fetched? Find(string query, bool art, string dir, ChatProfile who)
    {
        var words = query;
        for (var round = 0; round <= Loosen; round++)
        {
            var found = Fresh(words, art, who);
            foreach (var candidate in found.Take(Tries))
            {
                if (!PictureLog.Claim(candidate.Url))
                    continue;
                string? path = null;
                try
                {
                    path = Save(candidate, dir);
                }
                finally
                {
                    if (path == null)
                        PictureLog.Release(candidate.Url);
                }
                if (path != null)
                {
                    PictureLog.Save();
                    return new Fetched(path, candidate.Source);
                }
            }
            var space = words.LastIndexOf(' ');
            if (space < 0)
                break;
            words = words[..space].Trim();
        }
        return null;
    }

    /// <summary>안 받아 본 그림이 나올 때까지 검색 결과를 뒤쪽으로 넘긴다. 끝까지 없으면 빈 목록</summary>
    private static List<Candidate> Fresh(string words, bool art, ChatProfile who)
    {
        for (var page = 0; page < MaxPages; page++)
        {
            var (found, more) = art ? SearchArt(words, page, who) : Search(words, page);
            if (found.Count > 0 || !more)
                return found;
        }
        return new List<Candidate>();
    }

    private sealed record Candidate(string Url, int Score, int Order, string? Source);

    private const string ArtPage = "https://safebooru.org/index.php?page=post&s=view&id=";
    private const string PixivPage = "https://www.pixiv.net/artworks/";

    /// <summary>픽시브 그림 파일 주소 끝의 작품 번호 (…/110807512_p0.png)</summary>
    [GeneratedRegex(@"/(\d+)(?:_\w+)?\.\w+$")]
    private static partial Regex PixivFile();

    /// <summary>
    /// 세이프부루 글에 적힌 출처 페이지. 웹 주소가 아니면 세이프부루 글로.
    /// 픽시브 그림 파일 주소는 직접 열면 막혀서 작품 페이지로 바꾼다.
    /// </summary>
    public static string? ArtSource(string? source, string? id)
    {
        foreach (var word in WebUtility.HtmlDecode(source ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (WebPage(word) is not { } page)
                continue;
            var uri = new Uri(page);
            if (uri.Host.EndsWith(".pximg.net") || uri.Host.EndsWith(".pixiv.net"))
            {
                var m = PixivFile().Match(uri.AbsolutePath);
                if (m.Success)
                    return PixivPage + m.Groups[1].Value;
            }
            return page;
        }
        return long.TryParse(id, out var number) ? ArtPage + number : null;
    }

    /// <summary>http(s) 주소만 통과시킨다 — 남이 적은 글이라 그대로 실행하면 안 된다</summary>
    private static string? WebPage(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.AbsoluteUri : null;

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

    /// <summary>More 는 뒤에 결과가 더 있을 수 있는지</summary>
    private static (List<Candidate> Found, bool More) Search(string words, int page)
    {
        var body = Get(string.Format(Api, page * PhotoPage) + Uri.EscapeDataString("intitle:" + words + Avoid));
        var output = new List<Candidate>();
        var more = false;
        if (JsonNode.Parse(body)?["query"]?["pages"] is JsonObject pages)
        {
            more = pages.Count >= PhotoPage;
            foreach (var (_, item) in pages)
            {
                var info = item?["imageinfo"]?[0];
                var image = info?["thumburl"]?.ToString() ?? "";
                var width = info?["width"]?.GetValue<int>() ?? 0;
                var source = WebPage(info?["descriptionurl"]?.ToString());
                if (image.Length == 0 || width < MinWidth || PictureLog.Has(image, source))
                    continue;
                var index = item?["index"]?.GetValue<int>() ?? 0;
                output.Add(new Candidate(image, Score(item?["title"]?.ToString() ?? "", words), index, source));
            }
        }
        return (output.OrderByDescending(c => c.Score).ThenBy(c => c.Order).ToList(), more);
    }

    private static (List<Candidate> Found, bool More) SearchArt(string tags, int page, ChatProfile who)
    {
        var search = new System.Text.StringBuilder(ArtSearch(tags, who)).Append(" rating:general sort:score:desc");
        foreach (var tag in ArtBlock)
            search.Append(" -").Append(tag);
        var body = Get(string.Format(ArtApi, page) + Uri.EscapeDataString(search.ToString()));
        if (string.IsNullOrWhiteSpace(body))
            return (new List<Candidate>(), false);
        var output = new List<Candidate>();
        var more = false;
        if (JsonNode.Parse(body) is JsonArray posts)
        {
            more = posts.Count >= ArtPageSize;
            foreach (var post in posts)
            {
                if (post == null)
                    continue;
                var sample = post["sample"] is JsonValue sv && (sv.TryGetValue(out bool b) ? b : sv.ToString() == "true");
                var image = post[sample ? "sample_url" : "file_url"]?.ToString() ?? "";
                var source = ArtSource(post["source"]?.ToString(), post["id"]?.ToString());
                if (image.Length == 0 || PictureLog.Has(image, source) || !Usable(post, who.Series.WorkTag))
                    continue;
                output.Add(new Candidate(image, 0, output.Count, source));
            }
        }
        // 점수 높은 것 ArtPool 장 안에서 섞는다
        var pool = Math.Min(ArtPool, output.Count);
        var head = output.Take(pool).OrderBy(_ => Random.Shared.Next()).ToList();
        return (head.Concat(output.Skip(pool)).ToList(), more);
    }

    /// <summary>모델이 적은 태그를 실제 검색 조건으로 넓힌다 — 한 명이면 혼자 · 머리색까지, 작품 태그는 늘</summary>
    public static string ArtSearch(string tags, ChatProfile who)
    {
        var words = tags.Split(' ').ToList();
        var cast = words.Count(w => Hair.ContainsKey(w) || Others.Contains(w));
        if (cast == 0)
        {
            words.Insert(0, who.Tag);
            cast = 1;
        }
        words.Insert(1, who.Series.WorkTag);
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

    private static bool Usable(JsonNode post, string work)
    {
        if (!string.Equals(post["rating"]?.ToString() ?? "", "general", StringComparison.OrdinalIgnoreCase))
            return false;
        var tags = (post["tags"]?.ToString() ?? "").Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (!tags.Contains(work))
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
