using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

public sealed record ReviewSummaryResponse(int Id, string? AuthorId, string AuthorName, int Rating, string Title,
    string Body, DateTimeOffset CreatedAt, int HelpfulCount, bool HasVoted, bool CanVote, int TopicId, string TopicName);
public sealed record ReviewPageResponse(IReadOnlyList<ReviewSummaryResponse> Items,
    int Page, int PageSize, int TotalCount);

/// <summary>公開中のお題のレビュー一覧を認証なしで閲覧する。</summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReviewListController(ReviewOgiriDbContext db, UserManager<ApplicationUser> users) : ControllerBase
{
    private const int PageSize = 6;

    /// <summary>対象のお題のレビューを新着順または参考になった票数順で6件ずつ返す。</summary>
    /// <param name="topicId">公開中のお題ID。</param>
    /// <param name="page">1から始まるページ番号。</param>
    /// <param name="sort">newestは新着順（既定）、popularは票数の多い順。同票は投稿日・IDの降順。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>公開情報のみの一覧。ページ・並び順の不正は400、お題なし・削除済みは404。</returns>
    [HttpGet("api/topics/{topicId:int:min(1)}/reviews")]
    public async Task<ActionResult<ReviewPageResponse>> GetPageAsync(int topicId,
        [FromQuery] int page = 1, [FromQuery] string sort = "newest", CancellationToken cancellationToken = default)
    {
        if (page < 1 || (long)(page - 1) * PageSize > int.MaxValue)
            return BadRequest("ページ番号は1以上の有効な値を指定してください。");
        if (sort is not ("newest" or "popular"))
            return BadRequest("並び順はnewestまたはpopularを指定してください。");
        if (!await db.Topics.AnyAsync(topic => topic.Id == topicId, cancellationToken))
            return NotFound();

        return await ReadPageAsync(topicId, page, PageSize, sort, cancellationToken);
    }

    /// <summary>公開レビューをお題横断で20件ずつ返す。ページ番号・並び順が不正なら400を返す。</summary>
    [HttpGet("api/reviews")]
    public async Task<ActionResult<ReviewPageResponse>> GetFeedAsync([FromQuery] int page = 1,
        [FromQuery] string sort = "newest", CancellationToken cancellationToken = default)
    {
        const int pageSize = 20;
        if (page < 1 || (long)(page - 1) * pageSize > int.MaxValue ||
            sort is not ("newest" or "oldest" or "popular" or "least"))
            return BadRequest("ページ番号または並び順が不正です。");
        return await ReadPageAsync(null, page, pageSize, sort, cancellationToken);
    }

    private async Task<ActionResult<ReviewPageResponse>> ReadPageAsync(int? topicId, int page, int pageSize,
        string sort, CancellationToken cancellationToken)
    {
        // 削除済みのお題はフィルターで除外し、退会者の氏名や個人情報は公開しない。
        var user = User.Identity?.IsAuthenticated == true ? await users.GetUserAsync(User) : null;
        var voterId = user is { DeletedAt: null, EmailConfirmed: true } ? user.Id : null;
        var query = db.Reviews.AsNoTracking();
        if (topicId.HasValue) query = query.Where(review => review.TopicId == topicId);
        var count = await query.CountAsync(cancellationToken);
        var ranked = query.Select(review => new {
            Review = review,
            HelpfulCount = db.ReviewHelpfulVotes.Count(vote => vote.ReviewId == review.Id)
        });
        // 星評価ではなく受け取った票数を使用する。同票・同日時の並びが取得ごとに揺れないよう、IDで順序を確定する。
        var ordered = sort switch
        {
            "popular" => ranked.OrderByDescending(item => item.HelpfulCount).ThenByDescending(item => item.Review.CreatedAt).ThenByDescending(item => item.Review.Id),
            "least" => ranked.OrderBy(item => item.HelpfulCount).ThenByDescending(item => item.Review.CreatedAt).ThenByDescending(item => item.Review.Id),
            "oldest" => ranked.OrderBy(item => item.Review.CreatedAt).ThenBy(item => item.Review.Id),
            _ => ranked.OrderByDescending(item => item.Review.CreatedAt).ThenByDescending(item => item.Review.Id)
        };
        var items = await ordered
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new ReviewSummaryResponse(item.Review.Id,
                item.Review.Author != null && item.Review.Author.DeletedAt == null ? item.Review.AuthorId : null,
                item.Review.Author == null ? "ゲスト" : item.Review.Author.DeletedAt == null ? item.Review.Author.DisplayName : "退会済みユーザー",
                item.Review.Rating, item.Review.Title, item.Review.Body, item.Review.CreatedAt,
                item.HelpfulCount,
                voterId != null && db.ReviewHelpfulVotes.Any(vote => vote.ReviewId == item.Review.Id && vote.VoterId == voterId),
                voterId != null && item.Review.AuthorId != voterId, item.Review.TopicId, item.Review.Topic.Name))
            .ToArrayAsync(cancellationToken);
        return Ok(new ReviewPageResponse(items, page, pageSize, count));
    }
}
