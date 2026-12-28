using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Kyubey.Core;
using Kyubey.Fx;
using Kyubey.Fx.Styling;
using Kyubey.Index;
using Kyubey.Ui;

namespace Kyubey.Search;

/// <summary>
/// "new" 치면 뜨는 등록 창 (Java 판 AppRegisterDialog 그대로) — 단축 키워드 하나에 파일/사이트/명령어 중 하나를 묶는다.
/// "edit 키워드" 로 들어오면 등록해둔 내용으로 채워진 채 뜬다. 깔려만 있는 앱(installed.json)도 데려올 수 있다.
/// 창 아무 데나 파일 · 폴더 · 링크를 끌어다 놓아도 된다.
/// </summary>
public static class AppRegisterDialog
{
    private static string AppsPath => Paths.Json("apps.json");
    private static string SitesPath => Paths.Json("sites.json");
    private static string BookmarksPath => Paths.Json("bookmarks.json");
    private static string CmdsPath => Paths.Json("cmds.json");
    private static string AliasesPath => Paths.Json("aliases.json");
    private static string InstalledPath => Paths.Json("installed.json");

    private const string TypeApp = "app";
    private const string TypeSite = "site";
    private const string TypeCmd = "cmd";
    private const string DropActive = "dialog-root-drop";

    /// <summary>수정 모드로 열 때 원래 등록돼 있던 내용. Installed 는 깔려만 있던 앱에서 데려왔다는 표시</summary>
    private sealed record Existing(string Keyword, string Type, string? Value, string? Dir, string? Search, List<string> Aliases, bool Installed);

    /// <summary>친 글자를 단축 키워드 칸에 미리 채운 채로 연다</summary>
    public static void Show(Window? owner, Launcher launcher, string? keyword = null) => Open(owner, launcher, null, keyword);

    /// <summary>"edit 키워드" — 어느 쪽에도 없는 이름이면 창을 안 띄우고 알려만 준다</summary>
    public static void Edit(Window? owner, Launcher launcher, string keyword)
    {
        Existing? existing;
        try
        {
            existing = FindExisting(keyword);
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException)
        {
            Notice.Warn(owner, "등록해둔 걸 읽다가 오류가 났어 ㅠㅠ: " + e.Message);
            return;
        }
        if (existing == null)
        {
            Notice.Warn(owner, keyword + " 는 등록된 적도 없고, 깔려 있지도 않은 것 같아!\n\nnew 로 새로 만들 수 있어.");
            return;
        }
        Open(owner, launcher, existing, null);
    }

    private static void Open(Window? owner, Launcher launcher, Existing? existing, string? prefill)
    {
        var editing = existing != null;
        var dialog = new FxStage { AllowDrop = true };
        var adopting = editing && existing!.Installed;

        var heading = Label(!editing ? "새로 등록" : existing!.Keyword + (adopting ? " 등록하기" : " 고치기"));
        var adoptHint = new FxLabel("깔려만 있던 앱이야 — 별칭을 달아두면 짧은 이름으로도 부를 수 있어!", "dialog-path-label")
        {
            WrapText = true,
            MaxWidth = 330,
            Visibility = adopting ? Visibility.Visible : Visibility.Collapsed,
        };

        // ── 단축 키워드 ──
        var keywordField = new FxTextField("", "dialog-textfield") { PromptText = "예: 한글 / yt / dev서버", Width = 330, HorizontalAlignment = HorizontalAlignment.Left };
        if (editing)
            keywordField.Text = existing!.Keyword;
        else if (!string.IsNullOrWhiteSpace(prefill))
            keywordField.Text = prefill.Trim();

        // ── 별칭 ──
        var aliasField = new FxTextField("", "dialog-textfield") { PromptText = "같은 걸 부르는 다른 이름 (예: yt)" };
        FxBox.SetGrow(aliasField, true);
        var addAliasBtn = new FxButton("추가", "dialog-button");
        var aliasList = new FxListView<string>("dialog-alias-list") { MaxWidth = 330, HorizontalAlignment = HorizontalAlignment.Left, Width = 330 };
        var aliasHint = new FxLabel("지울 별칭은 더블클릭!", "dialog-path-label");

        void AliasesChanged()
        {
            var any = aliasList.Items.Count > 0;
            aliasList.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            aliasHint.Visibility = aliasList.Visibility;
            aliasList.Height = Math.Min(aliasList.Items.Count, 4) * 30 + 4;
        }
        aliasList.Items.CollectionChanged += (_, _) => AliasesChanged();
        AliasesChanged();

        void AddAlias()
        {
            var alias = aliasField.Text.Trim();
            if (alias.Length == 0)
                return;
            // 위젯이 첫 칸만 키워드로 보기 때문에 띄어쓰기가 있으면 영영 안 걸린다
            if (alias.Contains(' '))
            {
                Notice.Warn(dialog, "별칭에도 띄어쓰기를 넣지 말아줘!");
                return;
            }
            if (string.Equals(alias, keywordField.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                Notice.Warn(dialog, "별칭이 단축 키워드랑 똑같아!");
                return;
            }
            if (!aliasList.Items.Any(a => string.Equals(a, alias, StringComparison.OrdinalIgnoreCase)))
                aliasList.Items.Add(alias);
            aliasField.Clear();
        }
        addAliasBtn.Click += AddAlias;
        aliasField.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                AddAlias();
            }
        };
        aliasList.MouseDoubleClick += (_, _) => RemoveSelected(aliasList);
        aliasList.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Delete or Key.Back)
                RemoveSelected(aliasList);
        };

        var aliasRow = new FxHBox(8, aliasField, addAliasBtn) { Alignment = Pos.CenterLeft, Width = 330, HorizontalAlignment = HorizontalAlignment.Left };

        // ── 종류 ──
        var typeLabel = Label("종류");
        var typeGroup = new FxToggleGroup();
        var fileType = Radio("파일 / 폴더", typeGroup);
        var siteType = Radio("사이트", typeGroup);
        var cmdType = Radio("명령어", typeGroup);
        fileType.IsSelected = true;
        var typeBox = new FxHBox(14, fileType, siteType, cmdType) { Alignment = Pos.CenterLeft };

        // ── 파일 ──
        var pathLabel = new FxLabel("실행 파일이나 폴더를 골라줘~", "dialog-path-label") { WrapText = true, MaxWidth = 130 };
        string? selectedPath = null;
        var chooseFileBtn = new FxButton("파일 선택", "dialog-button");
        chooseFileBtn.Click += () =>
        {
            var chooser = new Microsoft.Win32.OpenFileDialog { Title = "실행 파일을 선택하세요", Filter = "실행 파일 (*.exe, *.lnk)|*.exe;*.lnk", DereferenceLinks = false };
            if (chooser.ShowDialog(dialog) != true)
                return;
            selectedPath = chooser.FileName;
            pathLabel.Text = Path.GetFileName(chooser.FileName);
            SuggestKeyword(keywordField, BaseName(Path.GetFileName(chooser.FileName)));
        };
        var chooseFolderBtn = new FxButton("폴더 선택", "dialog-button");
        chooseFolderBtn.Click += () =>
        {
            var chooser = new Microsoft.Win32.OpenFolderDialog { Title = "열 폴더를 선택하세요" };
            if (selectedPath != null && Directory.Exists(selectedPath))
                chooser.InitialDirectory = selectedPath;
            if (chooser.ShowDialog(dialog) != true)
                return;
            selectedPath = chooser.FolderName;
            pathLabel.Text = "📁 " + FolderName(chooser.FolderName);
            SuggestKeyword(keywordField, FolderName(chooser.FolderName));
        };
        var fileRow = new FxHBox(8, chooseFileBtn, chooseFolderBtn, pathLabel) { Alignment = Pos.CenterLeft };
        var fileBox = new FxVBox(8, fileRow);

        // ── 사이트 ──
        var urlField = new FxTextField("", "dialog-textfield") { PromptText = "예: https://www.youtube.com" };
        FxBox.SetGrow(urlField, true);
        var openBrowserBtn = new FxButton("브라우저 열기", "dialog-button");
        openBrowserBtn.Click += () =>
        {
            var url = NormalizeUrl(urlField.Text.Trim()) ?? "https://www.google.com";
            try
            {
                // 주소 속 & 에서 안 잘리게 rundll32 로 그대로 넘긴다
                Process.Start(new ProcessStartInfo("rundll32") { ArgumentList = { "url.dll,FileProtocolHandler", url }, UseShellExecute = false });
            }
            catch (Exception ex)
            {
                Notice.Warn(dialog, "브라우저를 못 열었어 ㅠㅠ: " + ex.Message);
            }
        };
        var urlRow = new FxHBox(8, urlField, openBrowserBtn) { Alignment = Pos.CenterLeft, Width = 330, HorizontalAlignment = HorizontalAlignment.Left };
        var siteBox = new FxVBox(8, Label("주소"), urlRow);

        // ── 명령어 ──
        var dirField = new FxTextField("", "dialog-textfield") { PromptText = "비워두면 기본 위치에서 실행" };
        FxBox.SetGrow(dirField, true);
        var chooseDirBtn = new FxButton("폴더 선택", "dialog-button");
        chooseDirBtn.Click += () =>
        {
            var chooser = new Microsoft.Win32.OpenFolderDialog { Title = "작업 폴더를 선택하세요" };
            if (Directory.Exists(dirField.Text.Trim()))
                chooser.InitialDirectory = dirField.Text.Trim();
            if (chooser.ShowDialog(dialog) == true)
                dirField.Text = chooser.FolderName;
        };
        var dirRow = new FxHBox(8, dirField, chooseDirBtn) { Alignment = Pos.CenterLeft, Width = 330, HorizontalAlignment = HorizontalAlignment.Left };
        var cmdField = new FxTextField("", "dialog-textfield") { PromptText = "예: npm run dev", Width = 330, HorizontalAlignment = HorizontalAlignment.Left };
        var cmdBox = new FxVBox(8, Label("작업 폴더"), dirRow, Label("명령어"), cmdField);

        void ShowType()
        {
            fileBox.Visibility = fileType.IsSelected ? Visibility.Visible : Visibility.Collapsed;
            siteBox.Visibility = siteType.IsSelected ? Visibility.Visible : Visibility.Collapsed;
            cmdBox.Visibility = cmdType.IsSelected ? Visibility.Visible : Visibility.Collapsed;
        }
        typeGroup.Changed += _ => ShowType();
        ShowType();

        var dropHint = new FxLabel("창 아무 데나 파일·폴더·링크를 끌어다 놔도 돼!", "dialog-path-label") { WrapText = true, MaxWidth = 330 };

        // ── 수정 모드면 원래 값으로 ──
        if (editing)
        {
            foreach (var alias in existing!.Aliases)
                aliasList.Items.Add(alias);
            switch (existing.Type)
            {
                case TypeSite:
                    siteType.IsSelected = true;
                    urlField.Text = existing.Value ?? "";
                    break;
                case TypeCmd:
                    cmdType.IsSelected = true;
                    cmdField.Text = existing.Value ?? "";
                    dirField.Text = existing.Dir ?? "";
                    break;
                default:
                    fileType.IsSelected = true;
                    selectedPath = existing.Value;
                    pathLabel.Text = FileDisplayName(existing.Value);
                    break;
            }
        }

        // ── 등록 / 취소 ──
        var registerBtn = new FxButton(editing && !adopting ? "고치기!" : "등록!", "dialog-button-primary");
        var cancelBtn = new FxButton("취소", "dialog-button");
        cancelBtn.Click += dialog.Close;

        registerBtn.Click += () =>
        {
            var keyword = keywordField.Text.Trim();
            if (keyword.Length == 0)
            {
                Notice.Warn(dialog, "단축 키워드를 입력해줘!");
                return;
            }
            // 깔려 있던 앱을 이름 그대로 데려오는 것만 띄어쓰기를 봐준다
            if (keyword.Contains(' ') && !adopting)
            {
                Notice.Warn(dialog, "단축 키워드에는 띄어쓰기를 넣지 말아줘!");
                return;
            }
            // 별칭 칸에 쳐놓고 "추가" 를 안 누른 것도 주워 담는다
            if (aliasField.Text.Trim().Length > 0)
            {
                AddAlias();
                if (aliasField.Text.Trim().Length > 0)
                    return;
            }

            var type = fileType.IsSelected ? TypeApp : siteType.IsSelected ? TypeSite : TypeCmd;
            try
            {
                if (fileType.IsSelected)
                {
                    if (selectedPath == null)
                    {
                        Notice.Warn(dialog, "실행 파일이나 폴더를 선택해줘!");
                        return;
                    }
                    RegisterFile(keyword, selectedPath);
                }
                else if (siteType.IsSelected)
                {
                    var url = NormalizeUrl(urlField.Text.Trim());
                    if (url == null)
                    {
                        Notice.Warn(dialog, "사이트 주소를 입력해줘!");
                        return;
                    }
                    var keepSearch = editing && existing!.Type == TypeSite ? existing.Search : null;
                    RegisterSite(keyword, url, keepSearch);
                }
                else
                {
                    var command = cmdField.Text.Trim();
                    if (command.Length == 0)
                    {
                        Notice.Warn(dialog, "실행할 명령어를 입력해줘!");
                        return;
                    }
                    var dir = dirField.Text.Trim();
                    if (dir.Length > 0 && !Directory.Exists(dir))
                    {
                        Notice.Warn(dialog, "그런 폴더는 없는 것 같아: " + dir);
                        return;
                    }
                    RegisterCmd(keyword, dir, command);
                }

                WriteAliases(keyword, type, aliasList.Items.ToList(), existing);

                // 이름을 바꿨거나 종류를 갈아탔으면 원래 자리는 치운다 (깔려만 있던 앱은 치울 자리가 없다)
                if (editing && !adopting && !(existing!.Keyword == keyword && existing.Type == type))
                    RemoveEntry(existing.Keyword, existing.Type);

                launcher.ReloadRegistry();
                dialog.Close();
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
            {
                Notice.Warn(dialog, "저장하다가 오류가 났어 ㅠㅠ: " + ex.Message);
            }
        };

        var buttonBox = new FxHBox(10, registerBtn, cancelBtn) { Alignment = Pos.CenterRight };

        var root = Css.Add(new FxVBox(12,
            heading, adoptHint,
            Label("단축 키워드"), keywordField,
            Label("별칭 (없어도 돼)"), aliasRow, aliasList, aliasHint,
            typeLabel, typeBox,
            fileBox, siteBox, cmdBox,
            dropHint, buttonBox), "dialog-root");
        root.Padding = new Thickness(24);
        root.Alignment = Pos.CenterLeft;
        root.Width = 380;

        dialog.Root = root;

        // ── 끌어다 놓기 ── 파일 / 링크일 때만 받는다 (그냥 글자 끌어 넣기는 입력칸이 받게)
        dialog.PreviewDragOver += (_, e) =>
        {
            if (!Droppable(e.Data))
                return;
            e.Effects = DragDropEffects.Copy;
            Css.Add(root, DropActive);
            e.Handled = true;
        };
        dialog.PreviewDragEnter += (_, e) =>
        {
            if (Droppable(e.Data))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        };
        dialog.PreviewDragLeave += (_, e) =>
        {
            // 창 밖으로 완전히 빠져나갔을 때만 테두리를 끈다
            var p = e.GetPosition(root);
            if (p.X < 0 || p.Y < 0 || p.X >= root.ActualWidth || p.Y >= root.ActualHeight)
                Css.Remove(root, DropActive);
        };
        dialog.PreviewDrop += (_, e) =>
        {
            if (!Droppable(e.Data))
                return;
            Css.Remove(root, DropActive);
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            {
                var dropped = files[0];
                var isDir = Directory.Exists(dropped);
                if (isDir && cmdType.IsSelected)
                    dirField.Text = dropped;
                else
                {
                    fileType.IsSelected = true;
                    selectedPath = dropped;
                    pathLabel.Text = isDir ? "📁 " + FolderName(dropped) : Path.GetFileName(dropped);
                    SuggestKeyword(keywordField, isDir ? FolderName(dropped) : BaseName(Path.GetFileName(dropped)));
                }
            }
            else
            {
                siteType.IsSelected = true;
                urlField.Text = DroppedUrl(e.Data) ?? "";
            }
            e.Handled = true;
        };

        dialog.ContentRendered += (_, _) =>
        {
            keywordField.Focus();
            if (editing)
                keywordField.SelectAll();
            else
                keywordField.End();
        };
        dialog.ShowAndWait(owner);
    }

    private static bool Droppable(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 })
            return true;
        return DroppedUrl(data) != null;
    }

    private static string? DroppedUrl(IDataObject data)
    {
        foreach (var format in new[] { "UniformResourceLocatorW", "UniformResourceLocator", DataFormats.UnicodeText, DataFormats.Text })
        {
            if (!data.GetDataPresent(format))
                continue;
            var raw = data.GetData(format);
            var text = raw switch
            {
                string s => s,
                MemoryStream m => format.EndsWith('W') ? System.Text.Encoding.Unicode.GetString(m.ToArray()) : System.Text.Encoding.Default.GetString(m.ToArray()),
                _ => null,
            };
            text = text?.Trim('\0', ' ', '\r', '\n');
            if (text != null && (text.StartsWith("http://") || text.StartsWith("https://")))
                return text;
        }
        return null;
    }

    /// <summary>키워드 칸이 비어 있으면 파일 이름으로 채운다 — 띄어쓰기가 있는 이름은 못 쓰니 건너뛴다</summary>
    private static void SuggestKeyword(FxTextField keywordField, string name)
    {
        if (keywordField.Text.Trim().Length > 0 || name.Length == 0 || name.Contains(' '))
            return;
        keywordField.Text = name;
    }

    private static string BaseName(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot > 0 ? fileName[..dot] : fileName;
    }

    /// <summary>드라이브 통째(D:\)는 이름이 비어서 경로를 그대로 쓴다</summary>
    private static string FolderName(string dir)
    {
        var name = Path.GetFileName(dir.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? Path.GetFullPath(dir) : name;
    }

    private static void RemoveSelected(FxListView<string> list)
    {
        if (list.Selected is { } picked)
            list.Items.Remove(picked);
    }

    private static string FileDisplayName(string? path)
    {
        if (path == null)
            return "";
        if (path.StartsWith(AppMapper.UwpPrefix))
            return path;
        return Directory.Exists(path) ? "📁 " + FolderName(path) : Path.GetFileName(path);
    }

    /// <summary>키워드로 등록해둔 걸 찾는다. 별칭을 쳐도 본체를 찾는다. 앱 &gt; 사이트 &gt; 명령어, 없으면 깔린 앱</summary>
    private static Existing? FindExisting(string raw)
    {
        var keyword = raw.Trim();
        if (keyword.Length == 0)
            return null;
        var apps = LoadMap<string>(AppsPath);
        var sites = LoadSites();
        var cmds = LoadMap<Launcher.CmdEntry>(CmdsPath);
        var aliases = LoadMap<Launcher.AliasEntry>(AliasesPath);

        var target = keyword;
        string? aliasType = null;
        var aliasKey = KeyIn(aliases, keyword);
        var aliased = aliasKey == null ? null : aliases[aliasKey];
        var registered = KeyIn(apps, keyword) != null || KeyIn(sites, keyword) != null || KeyIn(cmds, keyword) != null;
        if (!registered && aliased != null && !string.IsNullOrEmpty(aliased.Target))
        {
            target = aliased.Target;
            aliasType = aliased.Type;
        }

        if (KeyIn(apps, target) is { } appKey && (aliasType == null || aliasType == TypeApp))
            return new Existing(appKey, TypeApp, apps[appKey], null, null, AliasesOf(aliases, appKey, TypeApp), false);
        if (KeyIn(sites, target) is { } siteKey && (aliasType == null || aliasType == TypeSite))
        {
            var site = sites[siteKey];
            return new Existing(siteKey, TypeSite, site.Home, null, site.Search, AliasesOf(aliases, siteKey, TypeSite), false);
        }
        if (KeyIn(cmds, target) is { } cmdKey && (aliasType == null || aliasType == TypeCmd))
        {
            var entry = cmds[cmdKey];
            return new Existing(cmdKey, TypeCmd, entry.Cmd, entry.Dir, null, AliasesOf(aliases, cmdKey, TypeCmd), false);
        }
        if (aliasType == null || aliasType == TypeApp)
        {
            var installed = LoadMap<string>(InstalledPath);
            if (KeyIn(installed, target) is { } name)
                return new Existing(name, TypeApp, installed[name], null, null, AliasesOf(aliases, name, TypeApp), true);
        }
        return null;
    }

    /// <summary>맵에 적힌 원래 이름 — 친 대로 있으면 그것, 없으면 대소문자만 다른 것</summary>
    private static string? KeyIn<T>(Dictionary<string, T> map, string name)
    {
        if (map.ContainsKey(name))
            return name;
        return map.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> AliasesOf(Dictionary<string, Launcher.AliasEntry> aliases, string keyword, string type) =>
        aliases.Where(e => PointsAt(e.Value, keyword, type)).Select(e => e.Key).ToList();

    private static bool PointsAt(Launcher.AliasEntry? entry, string keyword, string type) =>
        entry != null && string.Equals(keyword, entry.Target, StringComparison.OrdinalIgnoreCase) && type == entry.Type;

    private static string? NormalizeUrl(string raw)
    {
        if (raw.Length == 0)
            return null;
        return raw.StartsWith("http://") || raw.StartsWith("https://") ? raw : "https://" + raw;
    }

    private static FxRadioButton Radio(string text, FxToggleGroup group) => new(text, "dialog-label") { Group = group };

    private static FxLabel Label(string text) => new(text, "dialog-label");

    private static void RegisterFile(string keyword, string path)
    {
        var apps = LoadMap<string>(AppsPath);
        apps[keyword] = path;
        JsonFiles.Write(AppsPath, apps);
    }

    /// <summary>검색 주소는 창에 칸이 없는 값이라 날리면 안 된다 — 이름을 바꿔 왔으면 keepSearch 를 옮겨 심는다</summary>
    private static void RegisterSite(string keyword, string url, string? keepSearch)
    {
        var sites = LoadSites();
        if (!sites.TryGetValue(keyword, out var entry))
            entry = new Launcher.SiteEntry { Search = keepSearch };
        entry.Home = url;
        sites[keyword] = entry;
        SaveSites(sites);
    }

    private static void RegisterCmd(string keyword, string dir, string command)
    {
        var cmds = LoadMap<Launcher.CmdEntry>(CmdsPath);
        cmds[keyword] = new Launcher.CmdEntry { Dir = dir.Length == 0 ? null : dir, Cmd = command };
        JsonFiles.Write(CmdsPath, cmds);
    }

    /// <summary>이 키워드를 가리키던 별칭을 싹 지우고 지금 목록으로 다시 깐다 (예전 키워드를 가리키던 것까지)</summary>
    private static void WriteAliases(string keyword, string type, List<string> current, Existing? old)
    {
        var aliases = LoadMap<Launcher.AliasEntry>(AliasesPath);
        foreach (var key in aliases.Where(e => PointsAt(e.Value, keyword, type) || (old != null && PointsAt(e.Value, old.Keyword, old.Type))).Select(e => e.Key).ToList())
            aliases.Remove(key);
        foreach (var alias in current)
            aliases[alias] = new Launcher.AliasEntry { Target = keyword, Type = type };
        JsonFiles.Write(AliasesPath, aliases);
    }

    private static void RemoveEntry(string keyword, string type)
    {
        switch (type)
        {
            case TypeApp:
            {
                var apps = LoadMap<string>(AppsPath);
                if (apps.Remove(keyword))
                    JsonFiles.Write(AppsPath, apps);
                break;
            }
            case TypeSite:
            {
                var sites = LoadSites();
                if (sites.Remove(keyword))
                    SaveSites(sites);
                break;
            }
            case TypeCmd:
            {
                var cmds = LoadMap<Launcher.CmdEntry>(CmdsPath);
                if (cmds.Remove(keyword))
                    JsonFiles.Write(CmdsPath, cmds);
                break;
            }
        }
    }

    private static Dictionary<string, T> LoadMap<T>(string path) =>
        File.Exists(path) ? JsonFiles.Read<Dictionary<string, T>>(path) ?? throw new IOException(Path.GetFileName(path) + " 를 못 읽었어") : new Dictionary<string, T>();

    /// <summary>검색 되는 사이트(sites.json) + 열기만 하는 사이트(bookmarks.json)</summary>
    private static Dictionary<string, Launcher.SiteEntry> LoadSites()
    {
        var sites = LoadMap<Launcher.SiteEntry>(SitesPath);
        foreach (var (k, v) in LoadMap<Launcher.SiteEntry>(BookmarksPath))
            sites[k] = v;
        return sites;
    }

    /// <summary>search 가 있으면 sites.json, 없으면 bookmarks.json 으로 나눠 쓴다</summary>
    private static void SaveSites(Dictionary<string, Launcher.SiteEntry> sites)
    {
        JsonFiles.Write(SitesPath, sites.Where(e => e.Value.Search != null).ToDictionary(e => e.Key, e => e.Value));
        JsonFiles.Write(BookmarksPath, sites.Where(e => e.Value.Search == null).ToDictionary(e => e.Key, e => e.Value));
    }
}
