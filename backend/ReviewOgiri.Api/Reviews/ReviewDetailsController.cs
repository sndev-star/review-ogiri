using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

public sealed record ReviewDetailResponse(int Id, int TopicId, string TopicName, string ImageUrl,
    string[] Tags, string? AuthorId, string AuthorName, int Rating, string Title, string Body,
    DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, int HelpfulCount, bool HasVoted, bool CanVote);

/// <summary>投稿後の閲覧と、自分の投稿の有無を確認する。</summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReviewDetailsController(ReviewOgiriDbContext db, UserManager<ApplicationUser> users) : ControllerBase
{
    /// <summary>公開中のお題に属するレビューを、認証なしで全文取得する。</summary>
    /// <param name="id">レビューID。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>公開情報のみを含むDTO。存在しない・お題が削除済みなら404。</returns>
    [HttpGet("api/reviews/{id:int:min(1)}")]
    public async Task<ActionResult<ReviewDetailResponse>> GetAsync(int id, CancellationToken cancellationToken)
    {
        // 非公開・削除済みのお題のレビューは返さない。退会後は氏名を公開せずレビューを残す。
        var review = await db.Reviews.AsNoTracking().Include(value => value.Author)
            .Include(value => value.Topic).ThenInclude(topic => topic.TopicTags).ThenInclude(link => link.Tag)
            .SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (review is null) return NotFound();
        // 公開閲覧はログイン不要。無効なCookieのユーザーは匿名と同じ投票状態を返す。
        var user = User.Identity?.IsAuthenticated == true ? await users.GetUserAsync(User) : null;
        var voterId = user is { DeletedAt: null, EmailConfirmed: true } ? user.Id : null;
        // 票数と本人の状態は1回のSQLで取得し、途中の取消による食い違いを防ぐ。
        var helpful = await db.Reviews.Where(value => value.Id == id).Select(value => new {
            Count = db.ReviewHelpfulVotes.Count(vote => vote.ReviewId == value.Id),
            HasVoted = voterId != null && db.ReviewHelpfulVotes.Any(vote => vote.ReviewId == value.Id && vote.VoterId == voterId)
        }).SingleOrDefaultAsync(cancellationToken);
        if (helpful is null) return NotFound();
        return Ok(new ReviewDetailResponse(review.Id, review.TopicId, review.Topic.Name,
            $"/api/topics/{review.TopicId}/image",
            review.Topic.TopicTags.Select(link => link.Tag.Name).OrderBy(name => name).ToArray(),
            review.Author is { DeletedAt: null } ? review.AuthorId : null,
            review.Author is null ? "ゲスト" : review.Author.DeletedAt is null ? review.Author.DisplayName : "退会済みユーザー",
            review.Rating, review.Title, review.Body, review.CreatedAt, review.UpdatedAt,
            helpful.Count, helpful.HasVoted, voterId is not null && review.AuthorId != voterId));
    }

    /// <summary>認証ユーザーの投稿IDと運営による非公開状態を返す。</summary>
    /// <param name="topicId">お題ID。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>本人の投稿状況。未投稿またはお題が非公開なら404、未認証・退会済み・未確認なら401。</returns>
    [Authorize]
    [HttpGet("api/topics/{topicId:int:min(1)}/reviews/mine")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetMineAsync(int topicId, CancellationToken cancellationToken)
    {
        // 他人のIDを入力として受けず、Cookieの本人情報で取得範囲を制限する。
        var user = await users.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null || !user.EmailConfirmed) return Unauthorized();
        var mine = await db.Reviews.IgnoreQueryFilters().AsNoTracking()
            .Where(review => review.TopicId == topicId && review.AuthorId == user.Id
                && review.Topic.DeletedAt == null && review.Topic.IsPublished)
            .Select(review => new { review.Id, IsHidden = review.HiddenAt != null })
            .SingleOrDefaultAsync(cancellationToken);
        return mine is null ? NotFound() : Ok(mine);
    }
}
