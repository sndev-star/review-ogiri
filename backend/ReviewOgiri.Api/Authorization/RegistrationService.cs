using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using ReviewOgiri.Api.Data;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ReviewOgiri.Api.Authorization;

/// <summary>未確認ユーザーの保存と、Identityによる確認リンクの発行・消費を担当する。</summary>
public sealed class RegistrationService(UserManager<ApplicationUser> users, ConfirmationCooldown cooldown)
{
    /// <summary>入力を検証して一般ユーザーを保存する。入力不備・重複時は項目別エラーを返す。</summary>
    public async Task<RegistrationResult> RegisterAsync(RegisterRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.DisplayName.Trim();
        var email = request.Email.Trim();
        if (name.Length is < 1 or > 30) errors["displayName"] = ["ユーザー名は1文字以上30文字以下で入力してください。"];
        if (email.Length > 254 || !new EmailAddressAttribute().IsValid(email)) errors["email"] = ["メールアドレスの形式を確認してください。"];
        if (request.Password.Length is < 8 or > 64) errors["password"] = ["パスワードは8文字以上64文字以下で入力してください。"];
        if (request.Password != request.PasswordConfirmation) errors["passwordConfirmation"] = ["パスワードが一致しません。"];
        if (!request.AcceptedPolicies) errors["acceptedPolicies"] = ["利用規約とプライバシーポリシーへの同意が必要です。"];
        if (errors.Count > 0) return new(null, errors);

        // 表示名とログインIDを分離する。メールをUserNameにも使い、DBの一意制約で同時登録を防ぐ。
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = name };
        IdentityResult result;
        try { result = await users.CreateAsync(user, request.Password); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UserNameIndex" })
        {
            // Identityの事前検証を同時に通過した場合も、DBの制約違反を項目別エラーへ変換する。
            return new(null, new() { ["email"] = ["このメールアドレスはすでに登録されています。"] }, true);
        }
        if (!result.Succeeded)
        {
            if (result.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
                errors["email"] = ["このメールアドレスはすでに登録されています。"];
            else errors["form"] = ["登録できませんでした。入力内容を確認してください。"];
            return new(null, errors, result.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"));
        }

        // 新規登録からの連続再発行も制限する。一般ユーザーには管理者ロールを付与しない。
        cooldown.TryAcquire(users.NormalizeEmail(email)!);
        return new(await IssueLinkAsync(user), errors);
    }

    /// <summary>未確認ユーザーへリンクを再発行する。連続操作は制限し、以前のリンクを無効化する。</summary>
    public async Task<ConfirmationResponse?> ResendAsync(string email)
    {
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null || user.DeletedAt is not null || user.EmailConfirmed)
            return new(null, "確認が必要なアカウントの場合に、確認リンクを発行します。");
        if (!cooldown.TryAcquire(users.NormalizeEmail(user.Email!)!)) return null;
        // SecurityStampを変えることで、再発行前のトークンを利用できなくする。
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            return new(null, "確認リンクを発行できませんでした。時間をおいて再度お試しください。");
        return await IssueLinkAsync(user);
    }

    /// <summary>有効かつ未使用のトークンだけを消費してメール確認済みにする。期限切れなどはfalse。</summary>
    public async Task<bool> ConfirmAsync(ConfirmEmailRequest request)
    {
        var user = await users.FindByIdAsync(request.UserId);
        if (user is null || user.DeletedAt is not null || user.EmailConfirmed) return false;
        string token;
        try { token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token)); }
        catch (FormatException) { return false; }
        // IdentityのConcurrencyStampにより、同時リクエストでも同じリンクで二重更新しない。
        return (await users.ConfirmEmailAsync(user, token)).Succeeded;
    }

    private async Task<ConfirmationResponse> IssueLinkAsync(ApplicationUser user)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        // フラグメントはHTTPリクエストへ含まれず、アクセスログへのトークン流出を避けられる。
        var link = $"/confirm-email#userId={Uri.EscapeDataString(user.Id)}&token={WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token))}";
        return new(link, "メールは送信していません。ローカル開発用の確認リンクを開いてください。");
    }
}

/// <summary>ローカル開発用の再発行間隔。期限後はキャッシュから除去して保持数を抑える。</summary>
public sealed class ConfirmationCooldown(IMemoryCache cache)
{
    private readonly object gate = new();

    /// <summary>同じアドレスに対する発行権を60秒に一度だけ取得する。</summary>
    public bool TryAcquire(string normalizedEmail)
    {
        lock (gate)
        {
            var key = "email-confirmation:" + normalizedEmail;
            if (cache.TryGetValue(key, out _)) return false;
            cache.Set(key, true, TimeSpan.FromSeconds(60));
            return true;
        }
    }
}

public sealed class RegisterRequest
{
    [Required(ErrorMessage = "ユーザー名を入力してください。"), StringLength(200, ErrorMessage = "ユーザー名は1文字以上30文字以下で入力してください。")]
    public string DisplayName { get; init; } = string.Empty;
    [Required(ErrorMessage = "メールアドレスを入力してください。"), StringLength(300, ErrorMessage = "メールアドレスは254文字以下で入力してください。")]
    public string Email { get; init; } = string.Empty;
    [Required(ErrorMessage = "パスワードを入力してください。"), StringLength(64, ErrorMessage = "パスワードは8文字以上64文字以下で入力してください。")]
    public string Password { get; init; } = string.Empty;
    [Required(ErrorMessage = "確認用パスワードを入力してください。"), StringLength(64, ErrorMessage = "確認用パスワードは64文字以下で入力してください。")]
    public string PasswordConfirmation { get; init; } = string.Empty;
    public bool AcceptedPolicies { get; init; }
}

public sealed class ResendConfirmationRequest
{
    [Required(ErrorMessage = "メールアドレスを入力してください。"), EmailAddress(ErrorMessage = "メールアドレスの形式を確認してください。"), StringLength(254, ErrorMessage = "メールアドレスは254文字以下で入力してください。")]
    public string Email { get; init; } = string.Empty;
}

public sealed class ConfirmEmailRequest
{
    [Required, StringLength(100)] public string UserId { get; init; } = string.Empty;
    [Required, StringLength(4096)] public string Token { get; init; } = string.Empty;
}

public sealed record ConfirmationResponse(string? LocalConfirmationUrl, string Message);
public sealed record RegistrationResult(ConfirmationResponse? Confirmation, Dictionary<string, string[]> Errors, bool Conflict = false);
