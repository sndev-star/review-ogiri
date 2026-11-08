using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ReviewOgiri.Api.Authorization;

/// <summary>一般ユーザー登録、確認メールの再送、メールアドレス確認を公開する。</summary>
[ApiController]
[Route("api/auth")]
[EnableRateLimiting("registration")]
public sealed class RegistrationController(RegistrationService registration, ConfirmationEmailSender sender,
    IWebHostEnvironment environment) : ControllerBase
{
    // 開発環境とlocalhostの両方に限定し、外部公開時に本人確認リンクを返さない。
    private bool CanUseLocalConfirmation => sender.AllowsLocalLink && environment.IsDevelopment() &&
        Uri.CheckHostName(Request.Host.Host) != UriHostNameType.Unknown &&
        (Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
         System.Net.IPAddress.TryParse(Request.Host.Host.Trim('[', ']'), out var address) && System.Net.IPAddress.IsLoopback(address));

    /// <summary>一般ユーザーを未確認状態で登録する。入力不備400、重複409、メール基盤未設定503。</summary>
    /// <param name="request">表示名、メール、パスワード、確認欄、規約への同意。</param>
    /// <returns>メール確認の案内。ローカルリンク方式の場合はリンクも返す。</returns>
    [HttpPost("register")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (!sender.IsConfigured && !CanUseLocalConfirmation) return DeliveryUnavailable();
        var result = await registration.RegisterAsync(request, cancellationToken);
        if (result.Confirmation is not null) return StatusCode(201, result.Confirmation);
        return StatusCode(result.Conflict ? 409 : 400,
            new { errors = result.Errors });
    }

    /// <summary>確認メールを再送する。入力不備400、連続操作429、未設定503。</summary>
    /// <param name="request">確認するメールアドレス。</param>
    /// <returns>共通の案内。ローカルリンク方式で未確認の場合はリンクも返す。</returns>
    [HttpPost("resend-confirmation")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendAsync(ResendConfirmationRequest request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (!sender.IsConfigured && !CanUseLocalConfirmation) return DeliveryUnavailable();
        var response = await registration.ResendAsync(request.Email, cancellationToken);
        if (response is not null) return Ok(response);
        Response.Headers.RetryAfter = "60";
        return StatusCode(429, new { message = "60秒以上おいてから、もう一度お試しください。" });
    }

    /// <summary>確認リンクを消費する。有効なら200、無効・期限切れ・使用済みなら400。</summary>
    /// <param name="request">ユーザーIDと確認トークン。</param>
    /// <returns>確認結果。確認だけではログインしない。</returns>
    [HttpPost("confirm-email")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmAsync(ConfirmEmailRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        return await registration.ConfirmAsync(request)
            ? Ok(new { message = "メールアドレスの確認が完了しました。ログインできます。" })
            : BadRequest(new { message = "確認リンクが無効、期限切れ、または使用済みです。確認リンクを再発行してください。" });
    }

    private ObjectResult DeliveryUnavailable() => StatusCode(503,
        new { message = "メール送信の準備ができていないため、現在は新規登録・確認リンクの再発行を利用できません。" });
}
