namespace ReviewOgiri.Api.Data;

/// <summary>複数のお題で共有する表示用タグ。</summary>
public class Tag
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public ICollection<TopicTag> TopicTags { get; set; } = [];
}
