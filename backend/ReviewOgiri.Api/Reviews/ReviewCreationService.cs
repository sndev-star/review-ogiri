using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Reviews;

/// <summary>レビュー入力の整形・検証、お題の公開状態確認、重複防止、保存を担当する。</summary>
public sealed class ReviewCreationService(ReviewOgiriDbContext db)
{
    /// <summary>公開中のお題へレビューを保存する。入力不備、非公開・存在しないお題、重複は保存しない。</summary>
    /// <param name="topicId">投稿先のお題ID。</param>
    /// <param name="authorId">Controllerが確認したログイン中のユーザーID。</param>
    /// <param name="request">評価・タイトル・本文。</param>
    /// <param name="cancellationToken">確認・保存の中断トークン。</param>
    /// <returns>保存内容、または入力不備・お題なし・重複の結果。</returns>
    public async Task<ReviewCreationResult> CreateAsync(int topicId, string authorId,
        CreateReviewRequest request, CancellationToken cancellationToken)
    {
        var title = request.Title?.Trim() ?? string.Empty;
        var body = request.Body?.Trim() ?? string.Empty;
        var errors = new Dictionary<string, string[]>();
        if (request.Rating is null or < 1 or > 5) errors[nameof(request.Rating)] = ["星評価は1〜5の整数で選択してください。"];
        if (title.Length is < 1 or > 50) errors[nameof(request.Title)] = ["タイトルは1文字以上50文字以下で入力してください。"];
        if (body.Length is < 1 or > 3000) errors[nameof(request.Body)] = ["本文は1文字以上3,000文字以下で入力してください。"];
        if (errors.Count > 0) return new(ReviewCreationStatus.Invalid, Errors: errors);

        // 確認から保存までお題行を共有ロックする。並行投稿は許し、削除・非公開化の更新は完了まで待たせる。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var topic = await db.Topics.FromSqlInterpolated(
            $"SELECT * FROM \"Topics\" WHERE \"Id\" = {topicId} AND \"DeletedAt\" IS NULL FOR SHARE")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (topic is null) return new(ReviewCreationStatus.TopicNotFound);

        if (await db.Reviews.AnyAsync(review => review.TopicId == topicId && review.AuthorId == authorId, cancellationToken))
            return Duplicate();

        var review = new Review { TopicId = topicId, AuthorId = authorId, Rating = request.Rating!.Value, Title = title, Body = body };
        db.Reviews.Add(review);
        try
        {
            // 一意制約でも重複を防ぐ。投稿日時はDBの既定値を取得し、更新日時は初回には設定しない。
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_Reviews_TopicId_AuthorId" })
        {
            // 同時投稿が事前確認を通過しても409へ変換する。失敗した行は追跡対象から外す。
            db.Entry(review).State = EntityState.Detached;
            return Duplicate();
        }
        return new(ReviewCreationStatus.Created, new(review.Id, review.TopicId, review.AuthorId,
            review.Rating, review.Title, review.Body, review.CreatedAt, review.UpdatedAt));
    }

    private static ReviewCreationResult Duplicate() => new(ReviewCreationStatus.Conflict,
        Errors: new() { ["Review"] = ["このお題にはすでにレビューを投稿しています。"] });
}
