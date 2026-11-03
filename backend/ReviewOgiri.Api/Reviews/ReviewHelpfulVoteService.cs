using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

public sealed record HelpfulVoteResponse(int HelpfulCount, bool HasVoted);
public enum HelpfulVoteStatus { Success, NotFound, Forbidden, Unauthorized }
public sealed record HelpfulVoteResult(HelpfulVoteStatus Status, HelpfulVoteResponse? Vote = null);

/// <summary>公開レビューへの投票・取消を、同じ操作の再送でも結果が変わらない形で保存する。</summary>
public sealed class ReviewHelpfulVoteService(ReviewOgiriDbContext db)
{
    /// <summary>本人の投票状態を設定し、保存後の票数と投票済み状態を返す。</summary>
    /// <param name="id">レビューID。</param>
    /// <param name="voterId">Controllerが認証・有効性を確認したユーザーID。</param>
    /// <param name="hasVoted">trueは投票、falseは取消。</param>
    /// <param name="cancellationToken">中断トークン。</param>
    /// <returns>成功時の票数と本人の状態。未存在・非公開はNotFound、自己投票はForbidden。</returns>
    public async Task<HelpfulVoteResult> SetAsync(int id, string voterId, bool hasVoted,
        CancellationToken cancellationToken)
    {
        var topicId = await db.Reviews.AsNoTracking().Where(review => review.Id == id)
            .Select(review => (int?)review.TopicId).SingleOrDefaultAsync(cancellationToken);
        if (topicId is null) return new(HelpfulVoteStatus.NotFound);

        // ロック順はお題→レビューに統一する。非公開化・削除が先に完了した場合は保存しない。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // 退会処理と直列化し、削除済みユーザーの票が後から保存されることを防ぐ。
        var voter = await db.Users.FromSqlInterpolated(
            $"SELECT * FROM \"AspNetUsers\" WHERE \"Id\" = {voterId} FOR SHARE")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (voter is null || voter.DeletedAt is not null || !voter.EmailConfirmed) return new(HelpfulVoteStatus.Unauthorized);
        var topic = await db.Topics.FromSqlInterpolated(
            $"SELECT * FROM \"Topics\" WHERE \"Id\" = {topicId.Value} AND \"DeletedAt\" IS NULL AND \"IsPublished\" = TRUE FOR SHARE")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (topic is null) return new(HelpfulVoteStatus.NotFound);
        // 同じレビューへの投票・取消を直列化し、票数の応答とレビュー削除との整合性を守る。
        var review = await db.Reviews.FromSqlInterpolated(
            $"SELECT * FROM \"Reviews\" WHERE \"Id\" = {id} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (review is null) return new(HelpfulVoteStatus.NotFound);
        if (review.AuthorId == voterId) return new(HelpfulVoteStatus.Forbidden);

        if (hasVoted)
        {
            // 再送時は既存票のID・投票日時を維持し、重複行を作らない。投票者はCookie由来の値のみ。
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"ReviewHelpfulVotes\" (\"ReviewId\", \"VoterId\") VALUES ({id}, {voterId}) ON CONFLICT (\"ReviewId\", \"VoterId\") DO NOTHING",
                cancellationToken);
        }
        else
        {
            // 他者の票には触れず、取消済みの再送も成功とする。
            await db.ReviewHelpfulVotes.Where(vote => vote.ReviewId == id && vote.VoterId == voterId)
                .ExecuteDeleteAsync(cancellationToken);
        }
        var count = await db.ReviewHelpfulVotes.CountAsync(vote => vote.ReviewId == id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(HelpfulVoteStatus.Success, new(count, hasVoted));
    }
}
