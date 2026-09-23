namespace ReviewOgiri.Api.Data;

/// <summary>お題とタグの多対多の関係。</summary>
public class TopicTag
{
    public Guid TopicId { get; set; }

    public Topic Topic { get; set; } = null!;

    public Guid TagId { get; set; }

    public Tag Tag { get; set; } = null!;
}
