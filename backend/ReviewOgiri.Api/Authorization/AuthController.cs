using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Authorization;

/// <summary>IdentityのCookie認証を画面から利用するAPI。</summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    IAntiforgery antiforgery,
    SignInManager<ApplicationUser> signIn,
    UserManager<ApplicationUser> users) : ControllerBase
{
    /// <summary>更新APIへ送る偽装送信対策トークンを返す。取得だけではログインしない。</summary>
    /// <returns>ヘッダーへ設定するトークン。</returns>
    [HttpGet("csrf")]
    public IActionResult GetCsrfToken()
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });
    }

    /// <summary>現在ログインしているユーザーを返す。未ログインや退会済みなら401。</summary>
    /// <returns>ユーザーID、表示名、メールアドレス、管理者権限。</returns>
    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserResponse>> GetCurrentUserAsync()
    {
        Response.Headers.CacheControl = "no-store";
        var user = await users.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null)
            return Unauthorized();

        return Ok(new CurrentUserResponse(user.Id, user.DisplayName, user.Email ?? string.Empty,
            User.IsInRole(AuthorizationPolicies.AdminRole)));
    }

    /// <summary>メールアドレスとパスワードでログインする。入力不備は400、認証失敗は401。</summary>
    /// <param name="request">メールアドレスとパスワード。</param>
    /// <returns>成功時はユーザー情報とセッションCookie。</returns>
    [HttpPost("login")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<CurrentUserResponse>> LoginAsync([FromBody] LoginRequest request)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || user.DeletedAt is not null)
            return Unauthorized(new { message = "メールアドレスまたはパスワードが正しくありません。" });

        // 未確認であることは正しいパスワードの持ち主だけに伝える。
        // CheckPasswordAsync単独では失敗回数を記録しないため、未確認ユーザーの誤入力も記録する。
        if (!user.EmailConfirmed && !await users.IsLockedOutAsync(user))
        {
            if (await users.CheckPasswordAsync(user, request.Password))
                return Unauthorized(new { code = "EMAIL_UNCONFIRMED", message = "メールアドレスの確認が必要です。" });
            await users.AccessFailedAsync(user);
            return Unauthorized(new { message = "メールアドレスまたはパスワードが正しくありません。" });
        }
        // 確認済みユーザーの失敗回数とロックアウトはIdentityに任せる。
        var result = await signIn.PasswordSignInAsync(user, request.Password,
            isPersistent: false, lockoutOnFailure: true);
        if (!result.Succeeded)
            return Unauthorized(new { message = "メールアドレスまたはパスワードが正しくありません。" });

        return Ok(new CurrentUserResponse(user.Id, user.DisplayName, user.Email ?? string.Empty,
            await users.IsInRoleAsync(user, AuthorizationPolicies.AdminRole)));
    }

    /// <summary>Cookieを破棄してログアウトする。成功時は204。</summary>
    /// <returns>本文のない成功応答。</returns>
    [HttpPost("logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LogoutAsync()
    {
        await signIn.SignOutAsync();
        return NoContent();
    }
}

/// <summary>ログインフォームから受け取る認証情報。</summary>
public sealed class LoginRequest
{
    [Required, EmailAddress, StringLength(254)]
    public string Email { get; init; } = string.Empty;

    [Required]
    public string Password { get; init; } = string.Empty;
}

/// <summary>画面に公開する最小限のログイン情報。</summary>
public sealed record CurrentUserResponse(string Id, string DisplayName, string Email, bool IsAdmin);
