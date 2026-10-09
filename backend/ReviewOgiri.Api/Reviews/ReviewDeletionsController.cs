using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

/// <summary>本人によるレビュー削除を受け付ける。</summary>
[ApiController]
[Authorize]
public sealed class ReviewDeletionsController(ReviewDeletionService deletions, UserManager<ApplicationUser> users) : ControllerBase
{
    /// <summary>Cookieの本人が投稿した公開レビューを削除する。管理者も他人の投稿は削除できない。</summary>
    /// <param name="id">レビューID。</param>
    /// <param name="request">削除確認時の更新日時。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功204、入力・CSRF不備400、未認証401、他人の投稿403、未存在・非公開404、競合409。</returns>
    [HttpDelete("api/reviews/{id:int:min(1)}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAsync(int id, [FromBody] DeleteReviewRequest request,
        CancellationToken cancellationToken)
    {
        // Cookie発行後の退会・未確認状態も、永続データを削除する前に拒否する。
        var user = await users.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null || !user.EmailConfirmed) return Unauthorized();
        var result = await deletions.DeleteAsync(id, user.Id, request, cancellationToken);
        return result switch {
            ReviewDeletionStatus.Deleted => NoContent(),
            ReviewDeletionStatus.NotFound => NotFound(),
            ReviewDeletionStatus.Forbidden => StatusCode(StatusCodes.Status403Forbidden),
            _ => Conflict(new { message = "別の画面で更新または削除されています。再読み込みしてください。" })
        };
    }
}
