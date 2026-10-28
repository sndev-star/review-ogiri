using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

public sealed record ReviewSummaryResponse(int Id, string? AuthorId, string AuthorName, int Rating, string Title,
    string Body, DateTimeOffset CreatedAt, int HelpfulCount, bool HasVoted, bool CanVote);
public sealed record ReviewPageResponse(IReadOnlyList<ReviewSummaryResponse> Items,
    int Page, int PageSize, int TotalCount);

/// <summary>公開中のお題のレビュー一覧を認証なしで閲覧する。</summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReviewListController(ReviewOgiriDbContext db, UserManager<ApplicationUser> users) : ControllerBase
{
    private const int PageSize = 6;

    /// <summary>対象のお題のレビューを新着順で6件ずつ返す。</summary>
    /// <param name="topicId">公開中のお題ID。</param>
    /// <param name="page">1から始まるページ番号。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>公開情報のみの一覧。ページ不正は400、お題なし・削除済みは404。</returns>
    [HttpGet("api/topics/{topicId:int:min(1)}/reviews")]
    public async Task<ActionResult<ReviewPageResponse>> GetPageAsync(int topicId,
        [FromQuery] int page = 1, CancellationToken cancellationToken = default)
    {
        if (page < 1 || (long)(page - 1) * PageSize > int.MaxValue)
            return BadRequest("ページ番号は1以上の有効な値を指定してください。");
        if (!await db.Topics.AnyAsync(topic => topic.Id == topicId, cancellationToken))
            return NotFound();

        // 削除済みのお題はフィルターで除外し、退会者の氏名や個人情報は公開しない。
        var user = User.Identity?.IsAuthenticated == true ? await users.GetUserAsync(User) : null;
        var voterId = user is { DeletedAt: null, EmailConfirmed: true } ? user.Id : null;
        var query = db.Reviews.AsNoTracking().Where(review => review.TopicId == topicId);
        var count = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(review => review.CreatedAt).ThenByDescending(review => review.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(review => new ReviewSummaryResponse(review.Id,
                review.Author.DeletedAt == null ? review.AuthorId : null,
                review.Author.DeletedAt == null ? review.Author.DisplayName : "退会済みユーザー",
                review.Rating, review.Title, review.Body, review.CreatedAt,
                db.ReviewHelpfulVotes.Count(vote => vote.ReviewId == review.Id),
                voterId != null && db.ReviewHelpfulVotes.Any(vote => vote.ReviewId == review.Id && vote.VoterId == voterId),
                voterId != null && review.AuthorId != voterId))
            .ToArrayAsync(cancellationToken);
        return Ok(new ReviewPageResponse(items, page, PageSize, count));
    }
}
