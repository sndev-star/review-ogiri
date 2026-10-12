namespace ReviewOgiri.Api.Data;

/// <summary>1人のユーザーによる1件のレビューへの「参考になった」票。取消時は行を削除する。</summary>
public class ReviewHelpfulVote
{
    public int Id { get; set; }
    public int ReviewId { get; set; }

    // 投票APIでは送信されたIDを信用せず、Cookieの本人IDを設定する。
    public string VoterId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public Review Review { get; set; } = null!;

    // 退会処理では本人が押した票を明示的に削除する。投稿者が受けた票は維持する。
    public ApplicationUser Voter { get; set; } = null!;
}
