using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Topics;

public sealed record TopicCreationResult(
    int? TopicId,
    bool IsConflict,
    Dictionary<string, string[]> Errors, bool NotFound = false)
{
    public static TopicCreationResult Created(int id) => new(id, false, []);

    public static TopicCreationResult Invalid(string field, string message) =>
        new(null, false, new Dictionary<string, string[]> { [field] = [message] });

    public static TopicCreationResult Conflict(string field, string message) =>
        new(null, true, new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>お題の入力検証と、Blob・DBにまたがる保存をまとめる。</summary>
public sealed class TopicCreationService(
    ReviewOgiriDbContext db,
    ITopicImageStore images,
    ILogger<TopicCreationService> logger)
{
    private const long MaxImageBytes = 5_000_000;

    /// <summary>
    /// 管理者のお題登録を処理する。成功時はID、入力不備や重複時は項目別のエラーを返す。
    /// 画像保存後にDB保存が失敗した場合は画像の削除を試みる。
    /// </summary>
    /// <param name="request">お題名、画像、タグを含む登録入力。</param>
    /// <param name="cancellationToken">検証・保存を中断するためのトークン。</param>
    /// <returns>作成したお題ID、または入力項目ごとの検証・重複エラー。</returns>
    public async Task<TopicCreationResult> CreateAsync(CreateTopicRequest request, CancellationToken cancellationToken)
        => await SaveAsync(request, null, cancellationToken);

    /// <summary>管理者のお題編集を処理する。画像省略時は保持し、未存在は404相当、古い入力は競合を返す。</summary>
    /// <param name="id">編集対象のお題ID。</param>
    /// <param name="request">お題名、任意の差し替え画像、タグ、読み込み時の版。</param>
    /// <param name="cancellationToken">処理中断のトークン。</param>
    /// <returns>保存したID、または検証・競合・未存在の結果。</returns>
    public async Task<TopicCreationResult> UpdateAsync(int id, CreateTopicRequest request, CancellationToken cancellationToken)
        => await SaveAsync(request, id, cancellationToken);

    private async Task<TopicCreationResult> SaveAsync(CreateTopicRequest request, int? id, CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            return TopicCreationResult.Invalid(nameof(request.Name), "お題名を入力してください。");
        if (name.Length > 50)
            return TopicCreationResult.Invalid(nameof(request.Name), "お題名は50文字以内で入力してください。");

        var tags = request.Tags.Select(tag => tag?.Trim() ?? string.Empty).ToArray();
        if (tags.Length > 5)
            return TopicCreationResult.Invalid(nameof(request.Tags), "タグは5個以内で設定してください。");
        if (tags.Any(string.IsNullOrWhiteSpace))
            return TopicCreationResult.Invalid(nameof(request.Tags), "空のタグは設定できません。");
        if (tags.Any(tag => tag.Length > 50))
            return TopicCreationResult.Invalid(nameof(request.Tags), "タグ名は50文字以内で入力してください。");
        if (tags.Distinct(StringComparer.Ordinal).Count() != tags.Length)
            return TopicCreationResult.Invalid(nameof(request.Tags), "同じタグを重複して設定できません。");

        var image = request.Image;
        if ((id is null && image is null) || image?.Length == 0)
            return TopicCreationResult.Invalid(nameof(request.Image), "お題画像を選択してください。");
        if (image?.Length > MaxImageBytes)
            return TopicCreationResult.Invalid(nameof(request.Image), "画像は5MB以下にしてください。");

        // 申告されたMIMEタイプだけでは偽装できるため、拡張子とファイル先頭も照合する。
        var extension = image is null ? "" : Path.GetExtension(image.FileName).ToLowerInvariant();
        var contentType = extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => null
        };
        if (image is not null && (contentType is null || !string.Equals(image.ContentType, contentType, StringComparison.OrdinalIgnoreCase)))
            return TopicCreationResult.Invalid(nameof(request.Image), "JPG・PNG・WebP形式の画像を選択してください。");

        if (image is not null)
        {
            await using var inspection = image.OpenReadStream();
            if (!await HasExpectedSignatureAsync(inspection, contentType!, cancellationToken))
                return TopicCreationResult.Invalid(nameof(request.Image), "画像ファイルの内容が形式と一致しません。");
        }

        // 先に重複を返して無駄な画像保存を避ける。並行登録はDBの一意制約でも検出する。
        // 行ロックから保存までをまとめ、同じお題の並行編集と公開状態の変更を直列化する。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        Topic topic;
        if (id is not null)
        {
            var rows = await db.Topics.FromSqlInterpolated(
                $"SELECT * FROM \"Topics\" WHERE \"Id\" = {id.Value} AND \"DeletedAt\" IS NULL FOR UPDATE")
                .IgnoreQueryFilters().ToListAsync(cancellationToken);
            if (rows.Count == 0) return new(null, false, [], true);
            topic = rows[0];
            await db.Entry(topic).Collection(value => value.TopicTags).Query().IgnoreQueryFilters().Include(link => link.Tag).LoadAsync(cancellationToken);
            if (request.ExpectedVersion != TopicEditResponse.VersionOf(topic))
                return TopicCreationResult.Conflict(nameof(request.ExpectedVersion), "別の画面で更新されています。最新のお題を読み込み直してください。");
        }
        else topic = new Topic { CreatedAt = DateTimeOffset.UtcNow };

        if (await db.Topics.IgnoreQueryFilters().AnyAsync(value => value.DeletedAt == null && value.Name == name && value.Id != (id ?? 0), cancellationToken))
            return TopicCreationResult.Conflict(nameof(request.Name), "同じ名前のお題が既にあります。");

        // 既存タグを共有し、新しいタグだけをお題とともに保存する。
        var existingTags = await db.Tags.Where(tag => tags.Contains(tag.Name)).ToListAsync(cancellationToken);
        var tagsByName = existingTags.ToDictionary(tag => tag.Name, StringComparer.Ordinal);
        topic.Name = name;
        topic.IsPublished = request.IsPublished;
        // 既存のタグ自体は共有されているため消さず、このお題との関連だけを変更する。
        foreach (var link in topic.TopicTags.Where(link => !tags.Contains(link.Tag.Name)).ToArray())
        {
            db.TopicTags.Remove(link);
            topic.TopicTags.Remove(link);
        }
        foreach (var tagName in tags)
        {
            if (topic.TopicTags.Any(link => link.Tag.Name == tagName)) continue;
            if (!tagsByName.TryGetValue(tagName, out var tag))
            {
                tag = new Tag { Id = Guid.NewGuid(), Name = tagName };
                tagsByName.Add(tagName, tag);
                // 編集対象は追跡済みなので、採番済みGUIDを持つ新しいタグも明示的に追加扱いにする。
                db.Tags.Add(tag);
            }
            var newLink = new TopicTag { Topic = topic, Tag = tag };
            topic.TopicTags.Add(newLink);
            if (id is not null) db.TopicTags.Add(newLink);
        }

        // BlobとDBは同一トランザクションにできないため、DB保存失敗時は下で画像削除を試みる。
        var oldBlobName = topic.ImageBlobName;
        string? newBlobName = null;
        if (image is not null)
        {
            await using var upload = image.OpenReadStream();
            newBlobName = await images.UploadAsync(upload, contentType!, extension, cancellationToken);
            topic.ImageBlobName = newBlobName;
        }

        try
        {
            if (id is null) db.Topics.Add(topic);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres)
        {
            if (newBlobName is not null) await CleanupImageAsync(newBlobName);
            if (postgres.ConstraintName == "IX_Topics_Name")
                return TopicCreationResult.Conflict(nameof(request.Name), "同じ名前のお題が既にあります。");
            if (postgres.ConstraintName == "IX_Tags_Name")
                return TopicCreationResult.Conflict(nameof(request.Tags), "同じタグが同時に登録されました。再度お試しください。");
            throw;
        }
        catch
        {
            if (newBlobName is not null) await CleanupImageAsync(newBlobName);
            throw;
        }

        // DBの参照が切り替わった後だけ旧画像を削除する。失敗しても保存成功は取り消さない。
        if (id is not null && newBlobName is not null) await CleanupImageAsync(oldBlobName);
        return TopicCreationResult.Created(topic.Id);
    }

    private async Task CleanupImageAsync(string blobName)
    {
        try
        {
            await images.DeleteAsync(blobName, CancellationToken.None);
        }
        catch (Exception exception)
        {
            // DB側のエラーを優先して返し、孤立画像の後片付け失敗はログに残す。
            logger.LogWarning(exception, "お題画像 {BlobName} の後片付けに失敗しました。", blobName);
        }
    }

    private static async Task<bool> HasExpectedSignatureAsync(Stream image, string contentType,
        CancellationToken cancellationToken)
    {
        var header = new byte[12];
        var bytesRead = 0;
        while (bytesRead < header.Length)
        {
            var read = await image.ReadAsync(header.AsMemory(bytesRead), cancellationToken);
            if (read == 0)
                break;
            bytesRead += read;
        }
        return contentType switch
        {
            "image/jpeg" => bytesRead >= 3 && header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff,
            "image/png" => bytesRead >= 8 && header.AsSpan(0, 8).SequenceEqual(
                new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }),
            "image/webp" => bytesRead >= 12 && header.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                header.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            _ => false
        };
    }
}
