using System.IO;
using Kyubey.Core;
using Kyubey.Search;

namespace Kyubey.Index;

/// <summary>
/// 고른 뿌리 폴더들 밑을 훑어 "폴더 이름 → 경로들" 로 dirs.json 에 적는다 (Java 판 FolderMapper 그대로).
/// src 가 있는 폴더는 프로젝트로 보고 안쪽은 안 훑는다. 못 여는 폴더는 건너뛴다.
/// </summary>
public static class FolderMapper
{
    /// <returns>찾은 폴더 이름 수</returns>
    public static int Run(IEnumerable<string> roots)
    {
        var folderMap = new Dictionary<string, List<string>>();
        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
                continue;
            var start = new DirectoryInfo(root);
            Visit(start, isRoot: true, folderMap);
        }
        JsonFiles.Write(Launcher.DirsPath, folderMap);
        return folderMap.Count;
    }

    private static void Visit(DirectoryInfo dir, bool isRoot, Dictionary<string, List<string>> map)
    {
        var name = dir.Name;
        // 뿌리 밑만 거른다 (뿌리 자체가 C:\GitHub 같은 이름이어도 통째로 빠지지 않게)
        if (!isRoot && Skipped(name))
            return;
        // 드라이브 통째(C:\)를 골랐으면 이름이 없다
        if (dir.Parent != null)
        {
            if (!map.TryGetValue(name, out var list))
                map[name] = list = new List<string>();
            list.Add(dir.FullName.TrimEnd('\\'));
        }
        if (!isRoot && Directory.Exists(Path.Combine(dir.FullName, "src")))
            return;

        IEnumerable<DirectoryInfo> children;
        try
        {
            children = dir.EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        foreach (var child in children)
        {
            // 정션 · 심볼릭 링크는 따라가지 않는다 (Java 의 walkFileTree 기본값과 같다)
            if (child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                continue;
            Visit(child, isRoot: false, map);
        }
    }

    /// <summary>node_modules, .git · .github 같은 git 폴더, godot 이 든 폴더</summary>
    private static bool Skipped(string name) =>
        name.Contains("node_modules") || name.StartsWith(".git") || name.Contains("godot");
}
