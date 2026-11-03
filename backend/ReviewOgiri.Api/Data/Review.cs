namespace ReviewOgiri.Api.Data;

/// <summary>1人の投稿者による、1つのお題へのレビュー。削除は行そのものを消して再投稿を可能にする。</summary>
public class Review
{
    public int Id { get; set; }

    public int TopicId { get; set; }

    // 投稿APIではリクエストの値を使わず、ログイン中のユーザーIDを設定する。
    public string AuthorId { get; set; } = string.Empty;

    public int Rating { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    // 新規投稿時はnull。編集APIで更新し、元のCreatedAtは維持する。
    public DateTimeOffset? UpdatedAt { get; set; }

    public Topic Topic { get; set; } = null!;

    // 退会後も匿名化されたユーザー行への参照を維持し、レビューを残す。
    public ApplicationUser Author { get; set; } = null!;
}
