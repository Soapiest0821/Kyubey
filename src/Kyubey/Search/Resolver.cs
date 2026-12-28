using System.Net;
using System.Text.RegularExpressions;

namespace Kyubey.Search;

/// <summary>
/// 친 글자 → 결과 목록 (Java 판 kyubey.search.Resolver 그대로).
/// 맵들은 Launcher 가 들고 있는 걸 그대로 받아 쓴다 — 다시 읽을 땐 내용만 갈아끼운다.
/// </summary>
public sealed partial class Resolver
{
    [GeneratedRegex(@"^[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)+(/\S*)?$")]
    private static partial Regex DomainPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>설치된 앱 후보를 한 번에 몇 개까지</summary>
    private const int InstalledLimit = 6;

    private readonly Launcher.Registry r;

    public Resolver(Launcher.Registry registry) => r = registry;

    private string ResolveAlias(string word, string expectedType) =>
        r.Aliases.TryGetValue(word, out var entry) && entry.Type == expectedType ? entry.Target : word;

    public List<SearchResult> Resolve(string input)
    {
        var trimmed = input.Trim();
        if (trimmed.Length == 0)
            return new List<SearchResult>();

        // "/" 로 시작하면 슬래시 명령어만
        if (trimmed.StartsWith('/'))
            return MatchSlash(trimmed[1..]);

        var results = new List<SearchResult>();
        var parts = Spaces().Split(trimmed, 2);

        // 위젯 자체 명령어 — 친 것 전부로 찾는다 ("채팅 삭제" 처럼 이름에 띄어쓰기가 있어서)
        results.AddRange(MatchBuiltins(trimmed));

        if (parts.Length == 1)
        {
            var rawWord = parts[0];
            var appWord = ResolveAlias(rawWord, "app");
            var siteWord = ResolveAlias(rawWord, "site");
            var cmdWord = ResolveAlias(rawWord, "cmd");

            if (r.Apps.TryGetValue(appWord, out var app))
                results.Add(new SearchResult("🚀 " + rawWord + " 실행하기", ResultType.App, app));

            if (r.Sites.TryGetValue(siteWord, out var site) && site.Home != null)
                results.Add(new SearchResult("🌐 " + rawWord + " 열기", ResultType.SiteHome, site.Home));

            if (r.Cmds.TryGetValue(cmdWord, out var cmd) && cmd.Cmd != null)
                results.Add(new SearchResult("🖥 " + cmd.Cmd + " 실행하기", ResultType.Cmd, cmd.Cmd, cmd.Dir));

            if (r.Dirs.ContainsKey(appWord))
            {
                foreach (var path in AllResultsSorted(appWord))
                    results.Add(new SearchResult("📁 " + path, ResultType.Folder, path));
            }
        }
        else
        {
            var firstKey = parts[0];
            var secondArg = parts[1];
            var siteWord = ResolveAlias(firstKey, "site");
            var cmdWord = ResolveAlias(firstKey, "cmd");

            // "edit yt" — 뒤는 통째로 키워드로
            if (string.Equals(Builtin.Edit.Keyword, firstKey, StringComparison.OrdinalIgnoreCase))
                results.Add(EditResult(secondArg));

            // 에디터 조합 (zed dev)
            if (r.Editors.TryGetValue(firstKey, out var editor) && r.Dirs.ContainsKey(secondArg))
            {
                foreach (var path in AllResultsSorted(secondArg))
                {
                    results.Add(new SearchResult(
                        "🛠 " + firstKey + "(으)로 " + secondArg + " 열기 [" + path + "]",
                        ResultType.EditorFolder, editor, path));
                }
            }

            // 사이트 검색 조합 (yt 고양이)
            if (r.Sites.TryGetValue(siteWord, out var site) && site.Search != null)
            {
                var query = WebUtility.UrlEncode(secondArg);
                // %s 가 있으면 그 자리에 끼운다 (경로에 들어가는 곳은 공백이 %20 이어야 함)
                var url = site.Search.Contains("%s")
                    ? site.Search.Replace("%s", query.Replace("+", "%20"))
                    : site.Search + query;
                results.Add(new SearchResult("🔎 " + firstKey + "에서 " + secondArg + " 검색", ResultType.SiteSearch, url));
            }

            // 등록해둔 명령어 뒤에 인자 붙이기
            if (r.Cmds.TryGetValue(cmdWord, out var cmd) && cmd.Cmd != null)
            {
                var full = cmd.Cmd + " " + secondArg;
                results.Add(new SearchResult("🖥 " + full + " 실행하기", ResultType.Cmd, full, cmd.Dir));
            }
        }

        // 등록 안 해둔, 그냥 설치돼 있는 앱들
        results.AddRange(MatchInstalled(trimmed, results));

        if (DomainPattern().IsMatch(trimmed))
        {
            var url = trimmed.StartsWith("http://") || trimmed.StartsWith("https://") ? trimmed : "https://" + trimmed;
            results.Add(new SearchResult("🌐 " + trimmed + " 열기", ResultType.SiteHome, url));
        }

        results.Add(new SearchResult("🔍 " + trimmed + " 검색하기!", ResultType.Google, trimmed));

        // 맨 밑 한 줄 — 아는 이름이면 고치러(edit), 아니면 새로 등록(new)
        var first = parts[0];
        var commandWord = string.Equals(Builtin.Edit.Keyword, first, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Builtin.New.Keyword, first, StringComparison.OrdinalIgnoreCase);
        if (!commandWord)
        {
            if (KnownName(trimmed))
                results.Add(EditResult(trimmed));
            else if (KnownName(first))
                results.Add(EditResult(first));
            else
                results.Add(NewResult(trimmed));
        }

        return results;
    }

    /// <summary>정확히 치면 언제나, 앞글자는 두 글자부터. "채팅 삭제" 만 앞글자 매칭에서 뺀다</summary>
    private static List<SearchResult> MatchBuiltins(string typed)
    {
        var q = typed.ToLowerInvariant();
        var output = new List<SearchResult>();
        foreach (var builtin in Builtin.All)
        {
            if (builtin.SlashOnly)
                continue;
            var byPrefix = q.Length >= 2 && builtin != Builtin.ClearChat && builtin.StartsWith(q);
            if (builtin.AnswersTo(q) || byPrefix)
                output.Add(builtin.AsResult());
        }
        return output;
    }

    private static List<SearchResult> MatchSlash(string typed)
    {
        var q = typed.Trim().ToLowerInvariant();
        return Builtin.Slash.Where(b => b.Keyword.StartsWith(q, StringComparison.Ordinal))
            .Select(b => b.AsSlashResult()).ToList();
    }

    /// <summary>등록해뒀거나 깔려 있는 이름인가 (대소문자 안 가림 — 맵이 이미 그렇게 짜여 있다)</summary>
    private bool KnownName(string word) =>
        r.Apps.ContainsKey(word) || r.Sites.ContainsKey(word) || r.Cmds.ContainsKey(word)
        || r.Aliases.ContainsKey(word) || r.Installed.ContainsKey(word);

    private static SearchResult NewResult(string keyword)
    {
        var shown = keyword.Trim();
        return new SearchResult("📦 " + (shown.Length == 0 ? "" : shown + " ") + Builtin.New.Label,
            ResultType.Builtin, Builtin.New.Keyword, shown);
    }

    private static SearchResult EditResult(string keyword)
    {
        var shown = keyword.Trim();
        return new SearchResult("📦 " + (shown.Length == 0 ? "" : shown + " ") + "수정하기",
            ResultType.Builtin, Builtin.Edit.Keyword, shown);
    }

    /// <summary>installed.json 을 느슨하게 찾는다 — 정확히 > 앞부분 > 중간 포함, 같은 등급이면 자주 쓴 것 · 짧은 이름 순</summary>
    private IEnumerable<SearchResult> MatchInstalled(string query, List<SearchResult> existing)
    {
        if (r.Installed.Count == 0)
            return Enumerable.Empty<SearchResult>();

        var q = query.ToLowerInvariant();
        var already = existing.Where(x => x.Type == ResultType.App).Select(x => x.Primary).ToHashSet();

        var exact = new List<KeyValuePair<string, string>>();
        var prefix = new List<KeyValuePair<string, string>>();
        var partial = new List<KeyValuePair<string, string>>();

        foreach (var entry in r.Installed)
        {
            if (already.Contains(entry.Value))
                continue;
            var name = entry.Key.ToLowerInvariant();
            if (name == q)
                exact.Add(entry);
            else if (name.StartsWith(q, StringComparison.Ordinal))
                prefix.Add(entry);
            else if (q.Length >= 2 && name.Contains(q, StringComparison.Ordinal))
                partial.Add(entry);
        }

        r.Frequency.TryGetValue(query.Trim(), out var freq);
        int Count(string path) => freq != null && freq.TryGetValue(path, out var n) ? n : 0;

        IEnumerable<KeyValuePair<string, string>> Rank(List<KeyValuePair<string, string>> list) =>
            list.OrderByDescending(e => Count(e.Value)).ThenBy(e => e.Key.Length).ThenBy(e => e.Key, StringComparer.Ordinal);

        return Rank(exact).Concat(Rank(prefix)).Concat(Rank(partial))
            .Take(InstalledLimit)
            .Select(e => new SearchResult("🚀 " + e.Key + " 실행하기", ResultType.App, e.Value, null, e.Key))
            .ToList();
    }

    /// <summary>자주 고른 경로가 위로, 나머지는 dirs.json 순서대로</summary>
    private List<string> AllResultsSorted(string key)
    {
        r.Frequency.TryGetValue(key, out var freq);
        freq ??= new Dictionary<string, int>();
        var sorted = freq.OrderByDescending(e => e.Value).Select(e => e.Key).ToList();
        var raw = r.Dirs.TryGetValue(key, out var list) ? list : new List<string>();
        sorted.AddRange(raw.Distinct().Where(path => !freq.ContainsKey(path)));
        return sorted;
    }
}
