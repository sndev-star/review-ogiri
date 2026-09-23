using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Topics;

public sealed record TopicCreationResult(
    Guid? TopicId,
    bool IsConflict,
    Dictionary<string, string[]> Errors)
{
    public static TopicCreationResult Created(Guid id) => new(id, false, []);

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
        if (image is null || image.Length == 0)
            return TopicCreationResult.Invalid(nameof(request.Image), "お題画像を選択してください。");
        if (image.Length > MaxImageBytes)
            return TopicCreationResult.Invalid(nameof(request.Image), "画像は5MB以下にしてください。");

        // 申告されたMIMEタイプだけでは偽装できるため、拡張子とファイル先頭も照合する。
        var extension = Path.GetExtension(image.FileName).ToLowerInvariant();
        var contentType = extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => null
        };
        if (contentType is null || !string.Equals(image.ContentType, contentType, StringComparison.OrdinalIgnoreCase))
            return TopicCreationResult.Invalid(nameof(request.Image), "JPG・PNG・WebP形式の画像を選択してください。");

        await using (var inspection = image.OpenReadStream())
        {
            if (!await HasExpectedSignatureAsync(inspection, contentType, cancellationToken))
                return TopicCreationResult.Invalid(nameof(request.Image), "画像ファイルの内容が形式と一致しません。");
        }

        // 先に重複を返して無駄な画像保存を避ける。並行登録はDBの一意制約でも検出する。
        if (await db.Topics.AnyAsync(topic => topic.Name == name, cancellationToken))
            return TopicCreationResult.Conflict(nameof(request.Name), "同じ名前のお題が既にあります。");

        // 既存タグを共有し、新しいタグだけをお題とともに保存する。
        var existingTags = await db.Tags.Where(tag => tags.Contains(tag.Name)).ToListAsync(cancellationToken);
        var tagsByName = existingTags.ToDictionary(tag => tag.Name, StringComparer.Ordinal);
        var topic = new Topic
        {
            Id = Guid.NewGuid(),
            Name = name,
            CreatedAt = DateTimeOffset.UtcNow
        };
        foreach (var tagName in tags)
        {
            if (!tagsByName.TryGetValue(tagName, out var tag))
            {
                tag = new Tag { Id = Guid.NewGuid(), Name = tagName };
                tagsByName.Add(tagName, tag);
            }
            topic.TopicTags.Add(new TopicTag { Topic = topic, Tag = tag });
        }

        // BlobとDBは同一トランザクションにできないため、DB保存失敗時は下で画像削除を試みる。
        await using (var upload = image.OpenReadStream())
        {
            topic.ImageBlobName = await images.UploadAsync(upload, contentType, extension, cancellationToken);
        }

        try
        {
            db.Topics.Add(topic);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres)
        {
            await CleanupImageAsync(topic.ImageBlobName);
            if (postgres.ConstraintName == "IX_Topics_Name")
                return TopicCreationResult.Conflict(nameof(request.Name), "同じ名前のお題が既にあります。");
            if (postgres.ConstraintName == "IX_Tags_Name")
                return TopicCreationResult.Conflict(nameof(request.Tags), "同じタグが同時に登録されました。再度お試しください。");
            throw;
        }
        catch
        {
            await CleanupImageAsync(topic.ImageBlobName);
            throw;
        }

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
