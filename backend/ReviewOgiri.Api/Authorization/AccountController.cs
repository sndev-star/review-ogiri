using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Authorization;

/// <summary>対象IDを入力から受け取らず、ログイン本人のアカウントだけを操作する。</summary>
[ApiController, Authorize]
[Route("api/mypage/account")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountController(AccountService accounts, UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn) : ControllerBase
{
    /// <summary>本人のパスワードを変更する。入力・CSRF不備400、未認証401、競合409。</summary>
    /// <param name="request">現在・新規・確認用のパスワード。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功時204。現在の端末のログインは維持する。</returns>
    [HttpPut("password"), ValidateAntiForgeryToken, EnableRateLimiting("account")]
    public async Task<IActionResult> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var id = users.GetUserId(User);
        if (id is null) return Unauthorized();
        var status = await accounts.ChangePasswordAsync(id, request, cancellationToken);
        if (status == AccountStatus.Unauthorized) return Unauthorized();
        if (status == AccountStatus.InvalidPassword)
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]> {
                ["currentPassword"] = ["現在のパスワードが正しくありません。"] }));
        if (status == AccountStatus.Conflict) return Conflict();
        if (status != AccountStatus.Success) return Problem(title: "パスワードを変更できませんでした。");
        // IdentityによるSecurityStampの更新に合わせ、この端末のCookieを再発行する。
        var user = await users.FindByIdAsync(id);
        if (user is null || user.DeletedAt is not null) return Unauthorized();
        await signIn.RefreshSignInAsync(user);
        return NoContent();
    }

    /// <summary>本人を退会させCookieを破棄する。CSRF不備400、未認証・退会済み401。</summary>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>レビューを保持した退会完了時204。</returns>
    [HttpDelete, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAsync(CancellationToken cancellationToken)
    {
        var id = users.GetUserId(User);
        if (id is null || await accounts.DeleteAsync(id, cancellationToken) == AccountStatus.Unauthorized) return Unauthorized();
        await signIn.SignOutAsync();
        return NoContent();
    }
}

public sealed class ChangePasswordRequest : IValidatableObject
{
    [Required(ErrorMessage = "現在のパスワードを入力してください。")]
    public string CurrentPassword { get; init; } = string.Empty;
    [Required(ErrorMessage = "新しいパスワードを入力してください。")]
    [StringLength(64, MinimumLength = 8, ErrorMessage = "新しいパスワードは8文字以上64文字以下で入力してください。")]
    public string NewPassword { get; init; } = string.Empty;
    [Required(ErrorMessage = "新しいパスワード（確認）を入力してください。")]
    [Compare(nameof(NewPassword), ErrorMessage = "新しいパスワードが一致しません。")]
    public string PasswordConfirmation { get; init; } = string.Empty;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (NewPassword == CurrentPassword)
            yield return new ValidationResult("現在と異なるパスワードを入力してください。", [nameof(NewPassword)]);
    }
}
