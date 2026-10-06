using System.ComponentModel.DataAnnotations;

namespace ReviewOgiri.Api.Reviews;

/// <summary>投稿フォームの入力。投稿者・ID・日時はクライアントから受け取らない。</summary>
public sealed class CreateReviewRequest
{
    [Required(ErrorMessage = "星評価を選択してください。")]
    [Range(1, 5, ErrorMessage = "星評価は1〜5の整数で選択してください。")]
    public int? Rating { get; init; }

    [Required(ErrorMessage = "タイトルを入力してください。")]
    public string Title { get; init; } = string.Empty;

    [Required(ErrorMessage = "本文を入力してください。")]
    public string Body { get; init; } = string.Empty;
}

/// <summary>投稿成功時に公開する保存内容。認証情報やEF Coreの参照オブジェクトは含めない。</summary>
public sealed record CreatedReviewResponse(int Id, int TopicId, string AuthorId, int Rating,
    string Title, string Body, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt);

public enum ReviewCreationStatus { Created, Invalid, TopicNotFound, Conflict }

public sealed record ReviewCreationResult(ReviewCreationStatus Status, CreatedReviewResponse? Review = null,
    Dictionary<string, string[]>? Errors = null);
