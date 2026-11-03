using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Authorization;

public enum AccountStatus { Success, Unauthorized, Conflict, InvalidPassword, Failed }

/// <summary>本人の認証情報の変更と、レビューを保持する退会処理を担当する。</summary>
public sealed class AccountService(ReviewOgiriDbContext db, UserManager<ApplicationUser> users)
{
    /// <summary>現在のパスワードを検証して変更する。退会との競合をユーザー行のロックで防ぐ。</summary>
    /// <param name="userId">Cookie由来の本人のID。</param>
    /// <param name="request">現在・新規・確認用パスワード。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功、認証切れ、現在のパスワード不一致、競合または保存失敗。</returns>
    public async Task<AccountStatus> ChangePasswordAsync(string userId, ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        if (user is null || user.DeletedAt is not null) return AccountStatus.Unauthorized;
        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            return result.Errors.Any(error => error.Code == "PasswordMismatch") ? AccountStatus.InvalidPassword
                : result.Errors.Any(error => error.Code == "ConcurrencyFailure") ? AccountStatus.Conflict : AccountStatus.Failed;
        await transaction.CommitAsync(cancellationToken);
        return AccountStatus.Success;
    }

    /// <summary>認証・個人情報と本人が押した票を一括削除する。投稿レビューと受けた票は保持する。</summary>
    /// <param name="userId">Cookie由来の本人のID。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功または退会済み・未存在による認証エラー。</returns>
    public async Task<AccountStatus> DeleteAsync(string userId, CancellationToken cancellationToken)
    {
        // 投票処理も同じユーザー行を先にロックするため、退会完了後に本人の票が追加されない。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        if (user is null || user.DeletedAt is not null) return AccountStatus.Unauthorized;
        await db.ReviewHelpfulVotes.IgnoreQueryFilters().Where(vote => vote.VoterId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.UserTokens.Where(item => item.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.UserLogins.Where(item => item.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.UserClaims.Where(item => item.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.UserRoles.Where(item => item.UserId == userId).ExecuteDeleteAsync(cancellationToken);

        // 通常登録ではメール必須だが、退会行には個人情報を残さないためEFで匿名化して保存する。
        // 識別子は外部キーと退会済みプロフィールURLのために維持し、メールの再登録も妨げない。
        user.UserName = $"deleted-{Guid.NewGuid():N}";
        user.NormalizedUserName = user.UserName.ToUpperInvariant();
        user.Email = null;
        user.NormalizedEmail = null;
        user.EmailConfirmed = false;
        user.PasswordHash = null;
        user.PhoneNumber = null;
        user.PhoneNumberConfirmed = false;
        user.TwoFactorEnabled = false;
        user.DisplayName = "退会済みユーザー";
        user.Biography = null;
        user.DeletedAt = DateTimeOffset.UtcNow;
        user.SecurityStamp = Guid.NewGuid().ToString();
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AccountStatus.Success;
    }

    private async Task<ApplicationUser?> LockUserAsync(string userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.FromSqlInterpolated($"SELECT * FROM \"AspNetUsers\" WHERE \"Id\" = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        // Cookie検証で既に追跡されていても、ロック取得後の最新値を使用する。
        if (user is not null) await db.Entry(user).ReloadAsync(cancellationToken);
        return user;
    }
}
