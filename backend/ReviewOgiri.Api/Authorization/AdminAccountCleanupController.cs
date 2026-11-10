using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ReviewOgiri.Api.Authorization;

/// <summary>管理者に未確認アカウントの対象件数の確認と手動削除を提供する。</summary>
[ApiController]
[Route("api/admin/unconfirmed-accounts")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminAccountCleanupController(UnconfirmedAccountCleanup cleanup) : ControllerBase
{
    /// <summary>整理の基準日時と現在の対象件数を返す。未認証401、権限不足403。</summary>
    [HttpGet]
    public async Task<IActionResult> PreviewAsync(CancellationToken cancellationToken)
    {
        var cutoff = UnconfirmedAccountCleanup.Cutoff;
        return Ok(new { cutoff, eligibleCount = await cleanup.CountAsync(cutoff, cancellationToken) });
    }

    /// <summary>確認時の基準日時で整理し、実際の削除件数を返す。日時やCSRFが不正なら400。</summary>
    [HttpPost("cleanup")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAsync(AccountCleanupRequest request, CancellationToken cancellationToken)
    {
        var cutoff = request.Cutoff!.Value.ToUniversalTime();
        // 確認後に7日を迎えたアカウントは次回の整理に回す。
        if (cutoff > UnconfirmedAccountCleanup.Cutoff) return BadRequest();
        return Ok(new { deletedCount = await cleanup.DeleteAsync(cutoff, cancellationToken) });
    }
}

public sealed class AccountCleanupRequest
{
    [Required]
    public DateTimeOffset? Cutoff { get; init; }
}
