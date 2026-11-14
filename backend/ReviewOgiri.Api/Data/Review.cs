namespace ReviewOgiri.Api.Data;

/// <summary>ゲストまたはアカウントによる、1つのお題へのレビュー。会員の投稿枠は非公開中も保持する。</summary>
public class Review
{
    public int Id { get; set; }

    public int TopicId { get; set; }

    // nullはゲスト投稿。アカウント投稿ではリクエストのIDを使わず、認証したユーザーIDを設定する。
    public string? AuthorId { get; set; }

    public int Rating { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    // 新規投稿時はnull。編集APIで更新し、元のCreatedAtは維持する。
    public DateTimeOffset? UpdatedAt { get; set; }

    public DateTimeOffset? HiddenAt { get; set; }

    public Topic Topic { get; set; } = null!;

    // 退会後も匿名化されたユーザー行への参照を維持し、レビューを残す。
    public ApplicationUser? Author { get; set; }
}

/// <summary>運営による非公開と再公開の履歴。本文は複製しない。</summary>
public sealed class ReviewModerationEvent
{
    public int Id { get; set; }
    public int ReviewId { get; set; }
    public string AdminId { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
    // 理由がnullのイベントは再公開を表す。
    public string? Reason { get; set; }
}
