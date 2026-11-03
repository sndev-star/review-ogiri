using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

/// <summary>ログインユーザー本人の「参考になった」票を操作する。</summary>
[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReviewHelpfulVotesController(ReviewHelpfulVoteService votes, UserManager<ApplicationUser> users) : ControllerBase
{
    /// <summary>公開レビューに投票する。既に投票済みならその票を維持する。</summary>
    /// <param name="id">レビューID。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功200と票数・本人の状態。CSRF不備400、未認証・退会・未確認401、自己投票403、未存在・非公開404。</returns>
    [HttpPut("api/reviews/{id:int:min(1)}/helpful")]
    [ValidateAntiForgeryToken]
    public Task<ActionResult<HelpfulVoteResponse>> PutAsync(int id, CancellationToken cancellationToken)
        => SetAsync(id, true, cancellationToken);

    /// <summary>本人の票だけを取り消す。取消済みの再送も成功する。</summary>
    /// <param name="id">レビューID。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功200と票数・本人の状態。CSRF不備400、未認証・退会・未確認401、本人のレビュー403、未存在・非公開404。</returns>
    [HttpDelete("api/reviews/{id:int:min(1)}/helpful")]
    [ValidateAntiForgeryToken]
    public Task<ActionResult<HelpfulVoteResponse>> DeleteAsync(int id, CancellationToken cancellationToken)
        => SetAsync(id, false, cancellationToken);

    private async Task<ActionResult<HelpfulVoteResponse>> SetAsync(int id, bool hasVoted, CancellationToken cancellationToken)
    {
        // Cookie発行後の退会・メール未確認も拒否し、入力から投票者IDを受け取らない。
        var user = await users.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null || !user.EmailConfirmed) return Unauthorized();
        var result = await votes.SetAsync(id, user.Id, hasVoted, cancellationToken);
        return result.Status switch {
            HelpfulVoteStatus.Success => Ok(result.Vote),
            HelpfulVoteStatus.NotFound => NotFound(),
            HelpfulVoteStatus.Unauthorized => Unauthorized(),
            _ => StatusCode(StatusCodes.Status403Forbidden, new { message = "自分のレビューには投票できません。" })
        };
    }
}
