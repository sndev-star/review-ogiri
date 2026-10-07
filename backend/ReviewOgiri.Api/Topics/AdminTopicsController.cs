using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReviewOgiri.Api.Authorization;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Topics;

/// <summary>管理者によるお題登録・編集のHTTP応答を組み立てる。</summary>
[ApiController]
[Route("api/admin/topics")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public sealed class AdminTopicsController(TopicCreationService creation, ReviewOgiriDbContext db) : ControllerBase
{
    /// <summary>管理者の編集用に現在のお題と上書き防止用の版を返す。未存在・削除済みは404。</summary>
    /// <param name="id">編集するお題ID。</param>
    /// <param name="cancellationToken">リクエスト中断のトークン。</param>
    /// <returns>編集用DTO。未認証401、権限不足403、未存在404。</returns>
    [HttpGet("{id:int:min(1)}")]
    public async Task<ActionResult<TopicEditResponse>> GetEditAsync(int id, CancellationToken cancellationToken)
    {
        var topic = await db.Topics.AsNoTracking().Include(value => value.TopicTags).ThenInclude(link => link.Tag)
            .SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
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
