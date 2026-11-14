using System.ComponentModel.DataAnnotations;

namespace ReviewOgiri.Api.Reviews;

/// <summary>投稿・編集フォームの共通入力。投稿者・ID・保存日時はサーバーが管理する。</summary>
public class CreateReviewRequest
{
    // ゲストとして投稿する意思を明示させ、ログイン切れで管理不能な投稿になることを防ぐ。
    public bool IsGuest { get; init; }

    [Required(ErrorMessage = "星評価を選択してください。")]
    [Range(1, 5, ErrorMessage = "星評価は1〜5の整数で選択してください。")]
    public int? Rating { get; init; }

    [Required(ErrorMessage = "タイトルを入力してください。")]
    public string Title { get; init; } = string.Empty;

    [Required(ErrorMessage = "本文を入力してください。")]
    public string Body { get; init; } = string.Empty;

    /// <summary>前後の空白を除いた内容と、投稿・編集共通の入力エラーを返す。</summary>
    public (string Title, string Body, Dictionary<string, string[]> Errors) ValidateInput()
    {
        var title = Title?.Trim() ?? string.Empty;
        var body = Body?.Trim() ?? string.Empty;
        var errors = new Dictionary<string, string[]>();
        if (Rating is null or < 1 or > 5) errors[nameof(Rating)] = ["星評価は1〜5の整数で選択してください。"];
        if (title.Length is < 1 or > 50) errors[nameof(Title)] = ["タイトルは1文字以上50文字以下で入力してください。"];
        if (body.Length is < 1 or > 3000) errors[nameof(Body)] = ["本文は1文字以上3,000文字以下で入力してください。"];
        return (title, body, errors);
    }
}

/// <summary>投稿成功時に公開する保存内容。認証情報やEF Coreの参照オブジェクトは含めない。</summary>
public sealed record CreatedReviewResponse(int Id, int TopicId, string? AuthorId, int Rating,
    string Title, string Body, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt);

public enum ReviewCreationStatus { Created, Invalid, TopicNotFound, Conflict }

public sealed record ReviewCreationResult(ReviewCreationStatus Status, CreatedReviewResponse? Review = null,
    Dictionary<string, string[]>? Errors = null);
