using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ReviewOgiri.Api.Authorization;

/// <summary>未ログインのユーザーにパスワード再設定を提供する。</summary>
[ApiController]
[Route("api/auth")]
[EnableRateLimiting("registration")]
public sealed class PasswordResetController(PasswordResetService resets, ConfirmationEmailSender sender) : ControllerBase
{
    /// <summary>再設定メールを申請する。入力不備400、連続操作429、メール基盤未設定503。</summary>
    /// <param name="request">登録時のメールアドレス。</param>
    /// <param name="cancellationToken">リクエストの中断通知。</param>
    /// <returns>登録の有無やメールの送信結果によらない共通案内。</returns>
    [HttpPost("forgot-password")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestAsync(ResendConfirmationRequest request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        // 再設定ではローカル環境でもリンクをAPI応答へ返さず、登録先メールの受信を必要とする。
        if (!sender.IsConfigured)
            return StatusCode(503, new { message = "メール送信の準備ができていないため、現在は再設定を利用できません。" });
        if (!await resets.RequestAsync(request.Email, cancellationToken))
        {
            Response.Headers.RetryAfter = "60";
            return StatusCode(429, new { message = "60秒以上おいてから、もう一度お試しください。" });
        }
        return Ok(new { message = "再設定できるアカウントの場合、メールをお送りします。届かない場合は迷惑メールフォルダもご確認ください。" });
    }

    /// <summary>新しいパスワードを保存する。入力不備や無効・期限切れ・使用済みリンクは400。</summary>
    /// <param name="request">ユーザーID、トークン、新しいパスワードと確認入力。</param>
    /// <returns>再設定の結果。成功後は新しいパスワードでログインが必要。</returns>
    [HttpPost("reset-password")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetAsync(ResetPasswordRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        return await resets.ResetAsync(request)
            ? Ok(new { message = "パスワードを再設定しました。新しいパスワードでログインしてください。" })
            : BadRequest(new { message = "再設定リンクが無効、期限切れ、または使用済みです。再設定メールをもう一度申請してください。" });
    }
}

public sealed class ResetPasswordRequest
{
    [Required, StringLength(100)] public string UserId { get; init; } = string.Empty;
    [Required, StringLength(4096)] public string Token { get; init; } = string.Empty;

    [Required(ErrorMessage = "新しいパスワードを入力してください。")]
    [StringLength(64, MinimumLength = 8, ErrorMessage = "パスワードは8文字以上64文字以下で入力してください。")]
    public string Password { get; init; } = string.Empty;

    [Required(ErrorMessage = "確認用パスワードを入力してください。")]
    [StringLength(64, ErrorMessage = "確認用パスワードは64文字以下で入力してください。")]
    [Compare(nameof(Password), ErrorMessage = "パスワードが一致しません。")]
    public string PasswordConfirmation { get; init; } = string.Empty;
}
