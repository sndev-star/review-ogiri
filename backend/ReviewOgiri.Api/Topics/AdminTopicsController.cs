using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReviewOgiri.Api.Authorization;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Topics;

/// <summary>管理者によるお題登録・編集・論理削除のHTTP応答を組み立てる。</summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/admin/topics")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public sealed class AdminTopicsController(TopicCreationService creation, ReviewOgiriDbContext db, ITopicImageStore images, TopicDeletionService deletion) : ControllerBase
{
    /// <summary>管理者へ公開・非公開のお題を24件ずつ返す。削除済みは除外し、不正なページは400。</summary>
    /// <param name="page">1から始まるページ番号。</param>
    /// <param name="cancellationToken">取得中断のトークン。</param>
    /// <returns>管理用一覧。未認証401、権限不足403。</returns>
    [HttpGet]
    public async Task<ActionResult<AdminTopicPageResponse>> GetPageAsync(int page = 1, CancellationToken cancellationToken = default)
    {
        const int pageSize = 24;
        if (page < 1 || (long)(page - 1) * pageSize > int.MaxValue) return BadRequest();
        // 管理者専用の取得に限り公開フィルターを解除し、削除条件は明示して維持する。
        var query = db.Topics.IgnoreQueryFilters().AsNoTracking().Where(value => value.DeletedAt == null);
        var count = await query.CountAsync(cancellationToken);
        var topics = await query.Include(value => value.TopicTags).ThenInclude(link => link.Tag)
            .OrderByDescending(value => value.CreatedAt).ThenByDescending(value => value.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var ids = topics.Select(value => value.Id).ToArray();
        var counts = await db.Reviews.IgnoreQueryFilters().Where(value => ids.Contains(value.TopicId) && value.Topic.DeletedAt == null)
            .GroupBy(value => value.TopicId).Select(group => new { Id = group.Key, Count = group.Count() })
            .ToDictionaryAsync(value => value.Id, value => value.Count, cancellationToken);
        return Ok(new AdminTopicPageResponse(topics.Select(value => new AdminTopicSummaryResponse(value.Id, value.Name,
            $"/api/admin/topics/{value.Id}/image", value.TopicTags.Select(link => link.Tag.Name).Order().ToArray(),
            value.CreatedAt, counts.GetValueOrDefault(value.Id), value.IsPublished, TopicEditResponse.VersionOf(value))).ToArray(), page, pageSize, count));
    }

    /// <summary>管理者専用に非公開を含むお題画像を返す。お題または画像なしは404。</summary>
    /// <param name="id">画像のお題ID。</param>
    /// <param name="cancellationToken">取得中断のトークン。</param>
    /// <returns>画像。未認証401、権限不足403。</returns>
    [HttpGet("{id:int:min(1)}/image")]
    public async Task<IActionResult> GetImageAsync(int id, CancellationToken cancellationToken)
    {
        var blob = await db.Topics.IgnoreQueryFilters().AsNoTracking().Where(value => value.Id == id && value.DeletedAt == null)
            .Select(value => value.ImageBlobName).SingleOrDefaultAsync(cancellationToken);
        if (blob is null) return NotFound();
        var content = await images.OpenReadAsync(blob, cancellationToken);
        if (content is null) return NotFound();
        var type = Path.GetExtension(blob).ToLowerInvariant() switch { ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", _ => "image/png" };
        // 認証済み管理者だけが利用する画像を共有キャッシュへ保存させない。
        Response.Headers.CacheControl = "no-store";
        return File(content, type);
    }
    /// <summary>管理者の編集用に現在のお題と上書き防止用の版を返す。未存在・削除済みは404。</summary>
    /// <param name="id">編集するお題ID。</param>
    /// <param name="cancellationToken">リクエスト中断のトークン。</param>
    /// <returns>編集用DTO。未認証401、権限不足403、未存在404。</returns>
    [HttpGet("{id:int:min(1)}")]
    public async Task<ActionResult<TopicEditResponse>> GetEditAsync(int id, CancellationToken cancellationToken)
    {
        var topic = await db.Topics.IgnoreQueryFilters().AsNoTracking().Include(value => value.TopicTags).ThenInclude(link => link.Tag)
            .SingleOrDefaultAsync(value => value.Id == id && value.DeletedAt == null, cancellationToken);
        return topic is null ? NotFound() : Ok(TopicEditResponse.From(topic));
    }

    /// <summary>管理者のお題編集を保存する。成功204、入力不備400、未認証401、権限不足403、未存在404、競合409。</summary>
    /// <param name="id">保存対象のお題ID。</param>
    /// <param name="request">画像省略時は現在の画像を保持する編集入力。</param>
    /// <param name="cancellationToken">リクエスト中断のトークン。</param>
    /// <returns>保存結果に応じたHTTP応答。</returns>
    [HttpPut("{id:int:min(1)}")]
    [ValidateAntiForgeryToken]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> UpdateAsync(int id, [FromForm] CreateTopicRequest request, CancellationToken cancellationToken)
    {
        var result = await creation.UpdateAsync(id, request, cancellationToken);
        if (result.NotFound) return NotFound();
        if (result.IsConflict) return Conflict(new ValidationProblemDetails(result.Errors) { Status = 409 });
        if (result.TopicId is null) return BadRequest(new ValidationProblemDetails(result.Errors) { Status = 400 });
        return NoContent();
    }

    /// <summary>管理者のお題を論理削除する。成功204、入力・CSRF不備400、未認証401、権限不足403、未存在404、競合409。</summary>
    /// <param name="id">削除するお題ID。</param>
    /// <param name="request">確認時のお題内容の版。</param>
    /// <param name="cancellationToken">処理中断のトークン。</param>
    /// <returns>削除結果に応じたHTTP応答。</returns>
    [HttpDelete("{id:int:min(1)}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAsync(int id, [FromBody] DeleteTopicRequest request, CancellationToken cancellationToken)
    {
        var result = await deletion.DeleteAsync(id, request.ExpectedVersion, cancellationToken);
        return result switch
        {
            TopicDeletionResult.NotFound => NotFound(),
            TopicDeletionResult.Conflict => Conflict(new ProblemDetails { Status = 409, Detail = "別の画面で更新されています。最新のお題を確認してから削除してください。" }),
            _ => NoContent()
        };
    }

    /// <summary>管理者のお題登録を受け付ける。</summary>
    /// <param name="request">お題名、画像、タグを含むフォーム入力。</param>
    /// <param name="cancellationToken">リクエスト中断時に処理を停止するトークン。</param>
    /// <returns>成功時は201とお題ID。入力不備は400、未認証は401、権限不足は403、重複は409。</returns>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6_000_000)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateAsync([FromForm] CreateTopicRequest request,
        CancellationToken cancellationToken)
    {
        var result = await creation.CreateAsync(request, cancellationToken);
        if (result.IsConflict)
            return Conflict(new ValidationProblemDetails(result.Errors) { Status = StatusCodes.Status409Conflict });
        if (result.TopicId is null)
            return BadRequest(new ValidationProblemDetails(result.Errors) { Status = StatusCodes.Status400BadRequest });

        return StatusCode(StatusCodes.Status201Created, new { id = result.TopicId.Value });
    }
}
