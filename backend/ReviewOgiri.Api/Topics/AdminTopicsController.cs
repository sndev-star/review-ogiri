using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReviewOgiri.Api.Authorization;

namespace ReviewOgiri.Api.Topics;

/// <summary>管理者によるお題登録のHTTP応答を組み立てる。</summary>
[ApiController]
[Route("api/admin/topics")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public sealed class AdminTopicsController(TopicCreationService creation) : ControllerBase
{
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
