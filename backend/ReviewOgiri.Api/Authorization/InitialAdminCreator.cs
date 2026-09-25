using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Authorization;

/// <summary>初期管理者だけをIdentityの標準機能で作成する。</summary>
public sealed class InitialAdminCreator(
    ReviewOgiriDbContext db,
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole> roles)
{
    /// <summary>
    /// 管理者がまだいない場合に限りユーザーとAdminロールを同時に保存する。
    /// 入力不備、管理者の存在、Identityの検証失敗時は保存せずエラーを返す。
    /// </summary>
    /// <param name="email">運営者が所有を確認したメールアドレス。</param>
    /// <param name="displayName">公開される表示名。</param>
    /// <param name="password">端末から非表示で入力したパスワード。</param>
    /// <param name="cancellationToken">処理を中断するためのトークン。</param>
    /// <returns>成功した場合は空配列、失敗した場合は説明を含む配列。</returns>
    public async Task<string[]> CreateAsync(string email, string displayName, string password,
        CancellationToken cancellationToken = default)
    {
        email = email.Trim();
        displayName = displayName.Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(displayName) || displayName.Length > 30)
            return ["メールアドレスと30文字以内の表示名を入力してください。"];

        // Identityの複数回の保存を一つにまとめ、ロール付与に失敗したユーザーを残さない。
        // Serializableにより、同時実行された初期化がともに「管理者なし」と判断することを防ぐ。
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        if (!await roles.RoleExistsAsync(AuthorizationPolicies.AdminRole))
            return ["Adminロールがありません。先にMigrationを適用してください。"];
        if ((await users.GetUsersInRoleAsync(AuthorizationPolicies.AdminRole)).Count > 0)
            return ["管理者は既に存在します。初期管理者の作成を中止しました。"];

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            DisplayName = displayName,
            // このコマンドは、運営者がメールアドレスの所有を確認した後だけ実行する。
            EmailConfirmed = true
        };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
            return created.Errors.Select(error => error.Description).ToArray();

        var assigned = await users.AddToRoleAsync(user, AuthorizationPolicies.AdminRole);
        if (!assigned.Succeeded)
            return assigned.Errors.Select(error => error.Description).ToArray();

        await transaction.CommitAsync(cancellationToken);
        return [];
    }
}
