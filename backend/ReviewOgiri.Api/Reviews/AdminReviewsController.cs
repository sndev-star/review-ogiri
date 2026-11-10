using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

public sealed record HiddenReviewSummary(int Id, string TopicName, string Title, DateTimeOffset HiddenAt, string? Reason);
public sealed record HiddenReviewPage(HiddenReviewSummary[] Items, int Page, int TotalPages);
public sealed record HiddenReviewDetail(int Id, string TopicName, string Title, string Body, int Rating,
    DateTimeOffset HiddenAt, string? Reason, bool CanRestore);

/// <summary>管理者によるレビューの非公開・確認・再公開を提供する。</summary>
[ApiController]
[Route("api/admin/reviews")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminReviewsController(ReviewOgiriDbContext db, ReviewModerationService moderation) : ControllerBase
{
    /// <summary>非公開レビューを非公開日時順で24件ずつ返す。不正なページは400。</summary>
    /// <returns>管理用一覧。未認証は401、権限不足は403。</returns>
    [HttpGet]
    public async Task<ActionResult<HiddenReviewPage>> GetPageAsync(int page = 1, CancellationToken cancellationToken = default)
    {
        const int pageSize = 24;
        if (page < 1 || (long)(page - 1) * pageSize > int.MaxValue) return BadRequest();
        var query = HiddenReviews();
        var count = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(review => review.HiddenAt).ThenByDescending(review => review.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(review => new HiddenReviewSummary(review.Id, review.Topic.Name, review.Title, review.HiddenAt!.Value,
                db.ReviewModerationEvents.Where(entry => entry.ReviewId == review.Id)
                    .OrderByDescending(entry => entry.Id).Select(entry => entry.Reason).FirstOrDefault()))
            .ToArrayAsync(cancellationToken);
        return Ok(new HiddenReviewPage(items, page, (int)Math.Ceiling(count / (double)pageSize)));
    }

    /// <summary>管理者に非公開レビューの本文と再公開可否を返す。対象外は404。</summary>
    [HttpGet("{id:int:min(1)}")]
    public async Task<ActionResult<HiddenReviewDetail>> GetAsync(int id, CancellationToken cancellationToken)
    {
        var review = await HiddenReviews().Where(review => review.Id == id)
            .Select(review => new HiddenReviewDetail(review.Id, review.Topic.Name, review.Title, review.Body, review.Rating,
                review.HiddenAt!.Value, db.ReviewModerationEvents.Where(entry => entry.ReviewId == review.Id)
                    .OrderByDescending(entry => entry.Id).Select(entry => entry.Reason).FirstOrDefault(),
                review.Topic.IsPublished && review.Topic.DeletedAt == null))
            .SingleOrDefaultAsync(cancellationToken);
        return review is null ? NotFound() : Ok(review);
    }

    /// <summary>理由と確認時点の版を受け取り、公開中のレビューを非公開にする。成功204、競合409。</summary>
    [HttpPost("{id:int:min(1)}/hide")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> HideAsync(int id, HideReviewRequest request, CancellationToken cancellationToken)
    {
        var reason = request.Reason.Trim();
        if (reason.Length == 0) return BadRequest();
        return ToResponse(await moderation.ChangeAsync(id, User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            reason, request.ExpectedUpdatedAt, cancellationToken));
    }

    /// <summary>確認時点の非公開日時を受け取り、レビューを再公開する。成功204、競合409。</summary>
    [HttpPost("{id:int:min(1)}/restore")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestoreAsync(int id, RestoreReviewRequest request, CancellationToken cancellationToken) =>
        ToResponse(await moderation.ChangeAsync(id, User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            null, request.ExpectedHiddenAt, cancellationToken));

    private IQueryable<Review> HiddenReviews() =>
        db.Reviews.IgnoreQueryFilters().AsNoTracking().Where(review => review.HiddenAt != null);

    private IActionResult ToResponse(ReviewModerationStatus status) => status switch
    {
        ReviewModerationStatus.Success => NoContent(),
        ReviewModerationStatus.NotFound => NotFound(),
        _ => Conflict(new { message = "レビューまたはお題の状態が変わりました。再読み込みしてください。" }),
    };
}

public sealed record HideReviewRequest([Required, StringLength(500)] string Reason, DateTimeOffset? ExpectedUpdatedAt);
public sealed record RestoreReviewRequest([Required] DateTimeOffset? ExpectedHiddenAt);
