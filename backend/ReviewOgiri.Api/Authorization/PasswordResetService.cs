using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Authorization;

/// <summary>確認済みユーザーへの再設定リンク送信とIdentityによる再設定を担当する。</summary>
public sealed class PasswordResetService(UserManager<ApplicationUser> users, ConfirmationCooldown cooldown,
    ConfirmationEmailSender sender)
{
    /// <summary>対象ユーザーへリンクを送信する。再送間隔内の場合だけfalseを返す。</summary>
    public async Task<bool> RequestAsync(string email, CancellationToken cancellationToken)
    {
        email = email.Trim();
        // 登録の有無を連続操作の応答から判別できないよう、ユーザー検索より先に制限する。
        if (!cooldown.TryAcquire(users.NormalizeEmail(email)!, "password-reset")) return false;
        var user = await users.FindByEmailAsync(email);
        if (user is not { EmailConfirmed: true, DeletedAt: null }) return true;

        var token = await users.GeneratePasswordResetTokenAsync(user);
        // フラグメントはHTTPで送信されないため、サーバーのURLログにトークンが残らない。
        var link = $"/reset-password#userId={Uri.EscapeDataString(user.Id)}&token={WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token))}";
        await sender.SendPasswordResetAsync(user.Email!, link, cancellationToken);
        return true;
    }

    /// <summary>有効なリンクでパスワードを更新する。無効・期限切れ・使用済み・競合の場合はfalse。</summary>
    public async Task<bool> ResetAsync(ResetPasswordRequest request)
    {
        string token;
        try { token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token)); }
        catch (FormatException) { return false; }

        var user = await users.FindByIdAsync(request.UserId);
        if (user is not { EmailConfirmed: true, DeletedAt: null }) return false;

        // 成功時にIdentityがSecurityStampを更新し、発行済みリンクとセッションが無効になる。
        // 同時に到着した更新はEF CoreのConcurrencyStampで二重成功を防ぐ。
        return (await users.ResetPasswordAsync(user, token, request.Password)).Succeeded;
    }
}

internal sealed class PasswordResetTokenOptions : DataProtectionTokenProviderOptions;

/// <summary>メール確認とは別の有効期限を使うIdentityの再設定トークン。</summary>
internal sealed class PasswordResetTokenProvider(IDataProtectionProvider dataProtection,
    IOptions<PasswordResetTokenOptions> options, ILogger<DataProtectorTokenProvider<ApplicationUser>> logger)
    : DataProtectorTokenProvider<ApplicationUser>(dataProtection, options, logger)
{
    public const string ProviderName = "ReviewOgiriPasswordReset";
    public const int ValidityMinutes = 30;
}
