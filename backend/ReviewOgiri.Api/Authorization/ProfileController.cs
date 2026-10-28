using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Authorization;

/// <summary>認証中の本人の公開プロフィールだけを取得・更新する。</summary>
[ApiController]
[Authorize]
[Route("api/mypage/profile")]
public sealed class ProfileController(UserManager<ApplicationUser> users) : ControllerBase
{
    /// <summary>編集用の現在値を返す。未認証・退会済みは401。</summary>
    /// <returns>ユーザー名と自己紹介。</returns>
    [HttpGet]
    public async Task<ActionResult<ProfileResponse>> GetAsync()
    {
        Response.Headers.CacheControl = "no-store";
        var user = await users.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null) return Unauthorized();
        return Ok(new ProfileResponse(user.DisplayName, user.Biography));
    }

    /// <summary>本人のプロフィールを保存する。入力不備・CSRF不備は400、未認証・退会済みは401、同時更新は409。</summary>
    /// <param name="request">ユーザー名と任意の自己紹介。</param>
    /// <returns>保存後のプロフィール。</returns>
    [HttpPut]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<ProfileResponse>> UpdateAsync(ProfileRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        var user = await users.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null) return Unauthorized();
        // 認証情報・権限・対象ユーザーIDを入力から受け取らず、公開情報の2項目だけを変更する。
        user.DisplayName = request.DisplayName.Trim();
        user.Biography = string.IsNullOrWhiteSpace(request.Biography) ? null : request.Biography;
        // Identityの同時更新検証を利用し、並行したアカウント更新を上書きしない。
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
            return result.Errors.Any(error => error.Code == "ConcurrencyFailure")
                ? Conflict(new { message = "別の処理で更新されました。再読み込みしてお試しください。" })
                : Problem(statusCode: 500, title: "プロフィールを保存できませんでした。");
        return Ok(new ProfileResponse(user.DisplayName, user.Biography));
    }
}

public sealed class ProfileRequest
{
    [Required(ErrorMessage = "ユーザー名を入力してください。")]
    [StringLength(30, ErrorMessage = "ユーザー名は30文字以内で入力してください。")]
    public string DisplayName { get; init; } = string.Empty;

    [StringLength(300, ErrorMessage = "自己紹介は300文字以内で入力してください。")]
    public string? Biography { get; init; }
}

public sealed record ProfileResponse(string DisplayName, string? Biography);
