using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

/// <summary>ゲストとログインユーザーによるレビュー投稿を受け付ける。</summary>
[ApiController]
[Route("api/topics/{topicId:int:min(1)}/reviews")]
public sealed class ReviewsController(ReviewCreationService creation, UserManager<ApplicationUser> users) : ControllerBase
{
    /// <summary>ゲスト・一般ユーザー・管理者が公開中のお題へレビューを投稿する。</summary>
    /// <param name="topicId">投稿先のお題ID。</param>
    /// <param name="request">星評価・タイトル・本文。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功201と保存内容。入力・CSRF・投稿区分不備400、アカウント無効401、お題なし404、投稿済み409、連続投稿429。</returns>
    [HttpPost]
    [EnableRateLimiting("guest-review")]
    [ValidateAntiForgeryToken]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(CreatedReviewResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> CreateAsync(int topicId, [FromBody] CreateReviewRequest request,
        CancellationToken cancellationToken)
    {
        // Cookieの発行後に退会・未確認へ変わったユーザーも、その時点のDB状態で拒否する。
        var authenticated = User.Identity?.IsAuthenticated == true;
        var user = authenticated ? await users.GetUserAsync(User) : null;
        if (authenticated && (user is null || user.DeletedAt is not null || !user.EmailConfirmed)) return Unauthorized();
        // ログイン切れをゲスト扱いして保存しない。別タブでログインした場合も投稿区分の再確認を求める。
        if (!authenticated && !request.IsGuest) return Unauthorized();
        if (authenticated && request.IsGuest)
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]> {
                ["Review"] = ["ログイン状態が変わりました。再読み込みして投稿者を確認してください。"]
            }) { Status = 400 });
        var result = await creation.CreateAsync(topicId, user?.Id, request, cancellationToken);
        return result.Status switch
        {
            ReviewCreationStatus.Created => StatusCode(StatusCodes.Status201Created, result.Review),
            ReviewCreationStatus.TopicNotFound => NotFound(new { message = "お題が見つかりません。" }),
            ReviewCreationStatus.Conflict => Conflict(new ValidationProblemDetails(result.Errors!) { Status = 409 }),
            _ => BadRequest(new ValidationProblemDetails(result.Errors!) { Status = 400 })
        };
    }
}
