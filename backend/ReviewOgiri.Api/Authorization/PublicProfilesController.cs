using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Authorization;

public sealed record PublicProfileReviewResponse(int Id, int TopicId, string TopicName, string ImageUrl,
    int Rating, string Title, string Body, DateTimeOffset CreatedAt, int HelpfulCount);
public sealed record PublicProfileReviewsResponse(IReadOnlyList<PublicProfileReviewResponse> Items,
    int Page, int PageSize, int TotalCount);
public sealed record PublicProfileResponse(bool IsDeleted, string DisplayName, string? Biography,
    PublicProfileReviewsResponse Reviews);
public sealed record DeletedProfileResponse(bool IsDeleted = true);

/// <summary>認証情報を含まない公開プロフィールと投稿レビューを提供する。</summary>
[ApiController]
[Route("api/users")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicProfilesController(ReviewOgiriDbContext db) : ControllerBase
{
    private const int PageSize = 10;

    /// <summary>公開中のお題への投稿を新着順・10件ずつ返す。本人も同じ公開情報を閲覧する。</summary>
    /// <param name="userId">表示対象のユーザーID。</param>
    /// <param name="page">1から始まるページ番号。</param>
    /// <param name="cancellationToken">要求の中断通知。</param>
    /// <returns>公開プロフィール。退会済みは状態のみ、存在しない場合は404、ページ不正は400。</returns>
    [HttpGet("{userId}")]
    public async Task<IActionResult> GetAsync(string userId, [FromQuery] int page = 1,
        CancellationToken cancellationToken = default)
    {
        if (page < 1 || (long)(page - 1) * PageSize > int.MaxValue)
            return BadRequest("ページ番号は1以上の有効な値を指定してください。");

        var user = await db.Users.AsNoTracking().Where(user => user.Id == userId)
            .Select(user => new { user.DisplayName, user.Biography, user.DeletedAt })
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null) return NotFound();
        // 過去のURLからアクセスされても、退会前の名前・紹介・投稿のまとまりを公開しない。
        if (user.DeletedAt is not null) return Ok(new DeletedProfileResponse());

        // Reviewの公開フィルターを利用し、本人や管理者にも非公開・削除済みのお題を返さない。
        var query = db.Reviews.AsNoTracking().Where(review => review.AuthorId == userId);
        var count = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(review => review.CreatedAt).ThenByDescending(review => review.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(review => new PublicProfileReviewResponse(review.Id, review.TopicId, review.Topic.Name,
                $"/api/topics/{review.TopicId}/image", review.Rating, review.Title, review.Body, review.CreatedAt,
                db.ReviewHelpfulVotes.Count(vote => vote.ReviewId == review.Id)))
            .ToArrayAsync(cancellationToken);
        return Ok(new PublicProfileResponse(false, user.DisplayName, user.Biography,
            new PublicProfileReviewsResponse(items, page, PageSize, count)));
    }
}
