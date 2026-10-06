using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

/// <summary>本人によるレビュー編集を受け付ける。</summary>
[ApiController]
[Authorize]
public sealed class ReviewUpdatesController(ReviewUpdateService updates, UserManager<ApplicationUser> users) : ControllerBase
{
    /// <summary>Cookieの本人が投稿した公開レビューの評価・タイトル・本文を変更する。</summary>
    /// <param name="id">レビューID。</param>
    /// <param name="request">変更内容と編集開始時の更新日時。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功204、入力・CSRF不備400、未認証401、他人のレビュー403、非公開404、競合409。</returns>
    [HttpPut("api/reviews/{id:int:min(1)}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateAsync(int id, [FromBody] UpdateReviewRequest request,
        CancellationToken cancellationToken)
    {
        // Cookie発行後に退会・未確認に変わった場合も、保存前に拒否する。
        var user = await users.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null || !user.EmailConfirmed) return Unauthorized();
        var result = await updates.UpdateAsync(id, user.Id, request, cancellationToken);
        return result.Status switch {
            ReviewUpdateStatus.Updated => NoContent(),
            ReviewUpdateStatus.NotFound => NotFound(),
            ReviewUpdateStatus.Forbidden => StatusCode(StatusCodes.Status403Forbidden),
            ReviewUpdateStatus.Conflict => Conflict(new { message = "別の画面で更新されています。再読み込みしてください。" }),
            _ => BadRequest(new ValidationProblemDetails(result.Errors!) { Status = 400 })
        };
    }
}
