using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Authorization;

/// <summary>期限を過ぎた未確認の一般アカウントを数え、必要に応じて削除する。</summary>
public sealed class UnconfirmedAccountCleanup(ReviewOgiriDbContext db, ILogger<UnconfirmedAccountCleanup> logger)
{
    public static DateTimeOffset Cutoff => DateTimeOffset.UtcNow.AddDays(-7);

    /// <summary>指定した登録日時の上限で削除対象の件数を返す。DBの更新は行わない。</summary>
    public Task<int> CountAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        EligibleUsers(cutoff).CountAsync(cancellationToken);

    /// <summary>削除時点で条件を満たすアカウントだけを物理削除し、実際に削除した件数を返す。</summary>
    public async Task<int> DeleteAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        if (cutoff > Cutoff) throw new ArgumentOutOfRangeException(nameof(cutoff));
        // 対象判定と削除を単一SQLにし、確定前にメール確認されたユーザーを除外する。
        // Identityの関連行はDBの外部キーで連動削除し、メールアドレスを再登録できるようにする。
        var count = await EligibleUsers(cutoff).ExecuteDeleteAsync(cancellationToken);
        logger.LogInformation("未確認アカウントの整理が完了しました。削除件数: {DeletedCount}", count);
        return count;
    }

    private IQueryable<ApplicationUser> EligibleUsers(DateTimeOffset cutoff) =>
        db.Users.Where(user => user.RegisteredAt != null && user.RegisteredAt <= cutoff
            && !user.EmailConfirmed && user.DeletedAt == null
            && !db.UserRoles.Any(role => role.UserId == user.Id)
            && !db.Reviews.IgnoreQueryFilters().Any(review => review.AuthorId == user.Id)
            && !db.ReviewHelpfulVotes.IgnoreQueryFilters().Any(vote => vote.VoterId == user.Id));
}
