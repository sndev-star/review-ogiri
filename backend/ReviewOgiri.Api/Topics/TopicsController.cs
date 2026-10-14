using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Topics;

/// <summary>公開中のお題を認証なしで閲覧するAPI。</summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/topics")]
public sealed class TopicsController(ReviewOgiriDbContext db, ITopicImageStore images) : ControllerBase
{
    private const int PageSize = 24;

    /// <summary>公開中のお題とタグ・レビュー集計を新着順で24件ずつ返す。</summary>
    /// <param name="page">1から始まるページ番号。</param>
    /// <param name="cancellationToken">リクエスト中断時に処理を停止するトークン。</param>
    /// <returns>一覧と総件数。ページ番号が範囲外の場合は400。</returns>
    [HttpGet]
    [ProducesResponseType(typeof(TopicPageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TopicPageResponse>> GetPageAsync(
        [FromQuery] int page = 1, CancellationToken cancellationToken = default)
    {
        if (page < 1 || (long)(page - 1) * PageSize > int.MaxValue)
            return BadRequest("ページ番号は1以上の有効な値を指定してください。");

        // EF Coreのクエリフィルターで非公開・削除済みのお題を公開対象から除外する。
        var query = db.Topics.AsNoTracking();
        var totalCount = await query.CountAsync(cancellationToken);
        var topics = await query
            .Include(topic => topic.TopicTags).ThenInclude(link => link.Tag)
            .OrderByDescending(topic => topic.CreatedAt)
            .ThenByDescending(topic => topic.Id)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);

        // 表示するページのお題だけをまとめて集計し、カードごとの追加問い合わせを避ける。
        var ids = topics.Select(topic => topic.Id).ToArray();
        var summaries = await db.Reviews.Where(review => ids.Contains(review.TopicId))
            .GroupBy(review => review.TopicId)
            .Select(group => new { TopicId = group.Key, Average = group.Average(review => (double)review.Rating), Count = group.Count() })
            .ToDictionaryAsync(summary => summary.TopicId, cancellationToken);
        var items = topics.Select(topic => new TopicSummaryResponse(
            topic.Id, topic.Name, ImageUrl(topic.Id),
            topic.TopicTags.Select(link => link.Tag.Name).OrderBy(name => name).ToArray(),
            topic.CreatedAt, summaries.GetValueOrDefault(topic.Id)?.Average,
            summaries.GetValueOrDefault(topic.Id)?.Count ?? 0)).ToArray();
        return Ok(new TopicPageResponse(items, page, PageSize, totalCount));
    }

    /// <summary>公開中のお題名、画像URL、タグとレビュー集計を返す。</summary>
    /// <param name="id">表示するお題のID。</param>
    /// <param name="cancellationToken">リクエスト中断時に処理を停止するトークン。</param>
    /// <returns>お題情報。存在しない、または削除済みの場合は404。</returns>
    [HttpGet("{id:int:min(1)}")]
    [ProducesResponseType(typeof(TopicDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TopicDetailResponse>> GetDetailAsync(
        int id, CancellationToken cancellationToken)
    {
        var topic = await db.Topics.AsNoTracking()
            .Include(value => value.TopicTags).ThenInclude(link => link.Tag)
            .SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (topic is null)
            return NotFound();

        var tags = topic.TopicTags.Select(link => link.Tag.Name).OrderBy(name => name).ToArray();
        // 同じクエリで平均と件数を求め、未投稿は平均なし・0件として扱う。
        var summary = await db.Reviews.Where(review => review.TopicId == id)
            .GroupBy(review => review.TopicId)
            .Select(group => new { Average = group.Average(review => (double)review.Rating), Count = group.Count() })
            .SingleOrDefaultAsync(cancellationToken);
        return Ok(new TopicDetailResponse(
            topic.Id, topic.Name, ImageUrl(topic.Id), tags, topic.CreatedAt, summary?.Average, summary?.Count ?? 0));
    }

    /// <summary>公開中のお題画像を非公開Blobコンテナから読み出す。</summary>
    /// <param name="id">画像を表示するお題のID。</param>
    /// <param name="cancellationToken">リクエスト中断時に処理を停止するトークン。</param>
    /// <returns>画像データ。お題または画像が存在しない場合は404。</returns>
    [HttpGet("{id:int:min(1)}/image")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetImageAsync(int id, CancellationToken cancellationToken)
    {
        // Blob名を公開せず、削除済みのお題の画像もIDから取得できないようにする。
        var blobName = await db.Topics.AsNoTracking()
            .Where(topic => topic.Id == id)
            .Select(topic => topic.ImageBlobName)
            .SingleOrDefaultAsync(cancellationToken);
        if (blobName is null)
            return NotFound();

        var content = await images.OpenReadAsync(blobName, cancellationToken);
        if (content is null)
            return NotFound();

        var contentType = Path.GetExtension(blobName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            _ => "image/png"
        };
        return File(content, contentType);
    }

    private static string ImageUrl(int id) => $"/api/topics/{id}/image";
}
