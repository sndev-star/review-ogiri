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
public sealed class RegistrationService(UserManager<ApplicationUser> users, ConfirmationCooldown cooldown,
    ConfirmationEmailSender sender)
{
    private static readonly ConfirmationResponse ResendNotice = new(null,
        "確認が必要なアカウントの場合に、確認メールをお送りします。届かない場合は迷惑メールを確認し、時間をおいてもう一度お試しください。");

    /// <summary>入力を検証して一般ユーザーを保存する。入力不備・重複時は項目別エラーを返す。</summary>
    public async Task<RegistrationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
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
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = name, RegisteredAt = DateTimeOffset.UtcNow };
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
        var link = await IssueLinkAsync(user);
        if (!sender.IsConfigured) return new(LocalLink(link), errors);

        // 送信に失敗しても登録は完了しているため、未確認のまま保存し、再送へ案内する。
        var sent = await sender.SendAsync(email, link, cancellationToken);
        return new(new(null, sent ? "確認メールを送信しました。メール内のリンクを開いてください。"
            : "登録しましたが、確認メールを送信できませんでした。60秒以上おいてから再発行してください。"), errors);
    }

    /// <summary>未確認ユーザーへリンクを再発行する。連続操作は制限し、以前のリンクを無効化する。</summary>
    public async Task<ConfirmationResponse?> ResendAsync(string email, CancellationToken cancellationToken)
    {
        email = email.Trim();
        // 送信方式では、登録されていないアドレスにも同じ再送間隔と応答を適用する。
        if (sender.IsConfigured && !cooldown.TryAcquire(users.NormalizeEmail(email)!)) return null;
        var user = await users.FindByEmailAsync(email);
        if (user is null || user.DeletedAt is not null || user.EmailConfirmed)
            return sender.IsConfigured ? ResendNotice : new(null, "確認が必要なアカウントの場合に、確認リンクを発行します。");
        if (!sender.IsConfigured && !cooldown.TryAcquire(users.NormalizeEmail(email)!)) return null;
        // SecurityStampを変えることで、再発行前のトークンを利用できなくする。
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            return sender.IsConfigured ? ResendNotice : new(null, "確認リンクを発行できませんでした。時間をおいて再度お試しください。");
        var link = await IssueLinkAsync(user);
        if (!sender.IsConfigured) return LocalLink(link);
        await sender.SendAsync(user.Email!, link, cancellationToken);
        return ResendNotice;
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

    private async Task<string> IssueLinkAsync(ApplicationUser user)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        // フラグメントはHTTPリクエストへ含まれず、アクセスログへのトークン流出を避けられる。
        return $"/confirm-email#userId={Uri.EscapeDataString(user.Id)}&token={WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token))}";
    }

    private static ConfirmationResponse LocalLink(string link) =>
        new(link, "メールは送信していません。ローカル開発用の確認リンクを開いてください。");
}

/// <summary>認証メールの発行間隔。期限後はキャッシュから除去して保持数を抑える。</summary>
public sealed class ConfirmationCooldown(IMemoryCache cache)
{
    private readonly object gate = new();

    /// <summary>メールの種類ごとに、同じアドレスへの発行権を60秒に一度だけ取得する。</summary>
    public bool TryAcquire(string normalizedEmail, string purpose = "email-confirmation")
    {
        lock (gate)
        {
            var key = purpose + ":" + normalizedEmail;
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
