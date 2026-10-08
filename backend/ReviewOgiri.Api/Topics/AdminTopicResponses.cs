namespace ReviewOgiri.Api.Topics;

public sealed record AdminTopicSummaryResponse(int Id, string Name, string ImageUrl, string[] Tags,
    DateTimeOffset CreatedAt, int ReviewCount, bool IsPublished, string Version);
public sealed record AdminTopicPageResponse(IReadOnlyList<AdminTopicSummaryResponse> Items, int Page, int PageSize, int TotalCount);
