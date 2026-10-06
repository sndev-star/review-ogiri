using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

/// <summary>ログインユーザーによるレビュー投稿を受け付ける。</summary>
[ApiController]
[Authorize]
[Route("api/topics/{topicId:int:min(1)}/reviews")]
public sealed class ReviewsController(ReviewCreationService creation, UserManager<ApplicationUser> users) : ControllerBase
{
    /// <summary>一般ユーザー・管理者が公開中のお題へレビューを投稿する。</summary>
    /// <param name="topicId">投稿先のお題ID。</param>
    /// <param name="request">星評価・タイトル・本文。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功201と保存内容。入力・CSRF不備400、未認証401、お題なし404、投稿済み409。</returns>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(CreatedReviewResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateAsync(int topicId, [FromBody] CreateReviewRequest request,
        CancellationToken cancellationToken)
    {
        // Cookieの発行後に退会・未確認へ変わったユーザーも、その時点のDB状態で拒否する。
        var user = await users.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null || !user.EmailConfirmed) return Unauthorized();
        var result = await creation.CreateAsync(topicId, user.Id, request, cancellationToken);
        return result.Status switch
        {
            ReviewCreationStatus.Created => StatusCode(StatusCodes.Status201Created, result.Review),
            ReviewCreationStatus.TopicNotFound => NotFound(new { message = "お題が見つかりません。" }),
            ReviewCreationStatus.Conflict => Conflict(new ValidationProblemDetails(result.Errors!) { Status = 409 }),
            _ => BadRequest(new ValidationProblemDetails(result.Errors!) { Status = 400 })
        };
    }
}
