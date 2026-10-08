using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Topics;

public sealed class DeleteTopicRequest
{
    [Required]
    public string ExpectedVersion { get; init; } = "";
}
public enum TopicDeletionResult { Deleted, NotFound, Conflict }

/// <summary>お題と関連データを保持したまま、管理・公開対象から除外する。</summary>
public sealed class TopicDeletionService(ReviewOgiriDbContext db)
{
    /// <summary>確認した版のお題を論理削除する。未存在・削除済みはNotFound、版の不一致はConflict。</summary>
    /// <param name="id">削除対象のお題ID。</param>
    /// <param name="expectedVersion">確認時のお題内容の版。</param>
    /// <param name="cancellationToken">処理中断のトークン。</param>
    /// <returns>削除・未存在・編集競合の結果。</returns>
    public async Task<TopicDeletionResult> DeleteAsync(int id, string expectedVersion, CancellationToken cancellationToken)
    {
        // 編集の排他ロック・レビュー保存の共有ロックと揃え、削除確認から保存までを一体にする。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var topics = await db.Topics.FromSqlInterpolated(
            $"SELECT * FROM \"Topics\" WHERE \"Id\" = {id} AND \"DeletedAt\" IS NULL FOR UPDATE")
            .IgnoreQueryFilters().ToListAsync(cancellationToken);
        if (topics.Count == 0) return TopicDeletionResult.NotFound;
        var topic = topics[0];
        await db.Entry(topic).Collection(value => value.TopicTags).Query().IgnoreQueryFilters()
            .Include(link => link.Tag).LoadAsync(cancellationToken);
        if (TopicEditResponse.VersionOf(topic) != expectedVersion) return TopicDeletionResult.Conflict;
        // 画像・タグ関連・レビューは消さない。復元操作はMVPでは提供しない。
        topic.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TopicDeletionResult.Deleted;
    }
}
