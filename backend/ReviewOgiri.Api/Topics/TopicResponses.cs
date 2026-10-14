namespace ReviewOgiri.Api.Topics;

/// <summary>お題一覧のカードへ表示する情報。平均評価・件数は保存済みレビューから算出する。</summary>
public sealed record TopicSummaryResponse(
    int Id,
    string Name,
    string ImageUrl,
    IReadOnlyList<string> Tags,
    DateTimeOffset CreatedAt,
    double? AverageRating,
    int ReviewCount);

/// <summary>24件ずつ表示するお題一覧。</summary>
public sealed record TopicPageResponse(
    IReadOnlyList<TopicSummaryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>お題の詳細画面に表示する情報。</summary>
public sealed record TopicDetailResponse(
    int Id,
    string Name,
    string ImageUrl,
    IReadOnlyList<string> Tags,
    DateTimeOffset CreatedAt,
    double? AverageRating,
    int ReviewCount);
