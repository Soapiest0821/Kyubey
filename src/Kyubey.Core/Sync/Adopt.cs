using System.Reflection;

namespace Kyubey.Sync;

/// <summary>
/// 화면이 든 목록을 파일에서 새로 읽은 것으로 맞춘다. 같은 id 면 들고 있던 객체를 그대로 두고 칸만 옮긴다 —
/// 답장하려고 집어 둔 말이나 고치는 중인 할 일이 옛 객체로 떨어져 나가지 않게.
/// </summary>
public static class Adopt
{
    public static void Into<T>(List<T> mine, IReadOnlyList<T> fresh, Func<T, string> id) where T : class
    {
        var known = new Dictionary<string, T>();
        foreach (var item in mine)
            known.TryAdd(id(item), item);
        var merged = new List<T>();
        foreach (var item in fresh)
        {
            // 같은 id 가 두 번 있으면 (있으면 안 되지만) 둘째부터는 새 객체로 — 한 객체를 두 번 넣지 않게
            if (!known.Remove(id(item), out var kept))
            {
                merged.Add(item);
                continue;
            }
            Copy(item, kept);
            merged.Add(kept);
        }
        mine.Clear();
        mine.AddRange(merged);
    }

    private static void Copy<T>(T from, T to)
    {
        foreach (var p in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.CanRead && p.CanWrite)
                p.SetValue(to, p.GetValue(from));
    }
}
