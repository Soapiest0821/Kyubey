namespace Kyubey.Chat;

/// <summary>
/// 수다 상대들이 나온 작품. 위젯에는 블아(Settings.Series)만 나온다.
/// 마마마는 data\dummy 에 넣어둔 예전 기록을 알아보려고 정의만 남겨뒀다.
/// </summary>
public sealed class ChatSeries
{
    public static readonly ChatSeries Madoka = new("madoka", "마마마", "마법소녀 마도카 마기카", "mahou_shoujo_madoka_magica");
    public static readonly ChatSeries BlueArchive = new("bluearchive", "블아", "블루 아카이브", "blue_archive");

    /// <summary>settings.json 의 bonds 에 쓰는 이름</summary>
    public string Id { get; }
    /// <summary>짧은 이름</summary>
    public string Label { get; }
    /// <summary>프롬프트에 적는 작품 이름</summary>
    public string Work { get; }
    /// <summary>세이프부루의 작품 태그</summary>
    public string WorkTag { get; }

    private ChatSeries(string id, string label, string work, string workTag)
    {
        Id = id;
        Label = label;
        Work = work;
        WorkTag = workTag;
    }

    public IReadOnlyList<ChatProfile> Members => ChatProfile.All.Where(p => p.Series == this).ToList();

    /// <summary>아직 아무도 안 골랐을 때 얘기하는 상대</summary>
    public ChatProfile Default => this == BlueArchive ? ChatProfile.Yuuka : ChatProfile.Homura;

    /// <summary>파트너가 없을 때 목표를 같이 쪼개 줄 상대</summary>
    public ChatProfile Helper => this == BlueArchive ? ChatProfile.Yuuka : ChatProfile.Madoka;

    public override string ToString() => Id;
}
