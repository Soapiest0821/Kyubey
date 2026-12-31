using System.IO;
using System.Text.Json;

namespace Kyubey.Core;

/// <summary>
/// 파일 쓰기를 화면 스레드 밖으로 미뤄 두는 곳 (Java 판 LateWriter 그대로).
/// 내용은 부르는 쪽에서 바이트로 다 구워서 넘긴다. 같은 파일에 쓸 게 밀려 있으면 마지막 것만 쓴다.
/// 꺼질 때 밀린 건 다 쓰고 끈다 (App.OnExit 가 SettleAll). 밀린 파일을 읽기 전엔 Settle 로 먼저 써둔다.
/// </summary>
public static class LateWriter
{
    private static readonly Dictionary<string, byte[]> pending = new();
    private static readonly object writeGate = new();

    public static void Write(string path, byte[] bytes)
    {
        bool fresh;
        lock (pending)
        {
            fresh = !pending.ContainsKey(path);
            pending[path] = bytes;
        }
        if (fresh)
            Task.Run(() => Settle(path));
    }

    /// <summary>값을 JSON(Java 판과 같은 들여쓰기)으로 구워 곧 쓴다</summary>
    public static void WriteJson<T>(string path, T value) => Write(path, JsonSerializer.SerializeToUtf8Bytes(value, JsonFiles.Options));

    /// <summary>path 에 밀린 게 있으면 지금 이 자리에서 쓴다</summary>
    public static void Settle(string path)
    {
        lock (writeGate)
        {
            byte[]? bytes;
            lock (pending)
            {
                if (pending.Remove(path, out bytes) == false)
                    bytes = null;
            }
            if (bytes != null)
                WriteNow(path, bytes);
        }
    }

    public static void SettleAll()
    {
        List<string> paths;
        lock (pending)
            paths = pending.Keys.ToList();
        foreach (var path in paths)
            Settle(path);
    }

    private static void WriteNow(string path, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
            JsonFiles.Tell(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine("[late] " + path + ": " + e.Message);
        }
    }
}
