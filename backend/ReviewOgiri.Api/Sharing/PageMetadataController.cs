using Microsoft.AspNetCore.Mvc;

namespace ReviewOgiri.Api.Sharing;

/// <summary>SPA内での画面遷移にも、初回HTMLと同じ公開メタ情報を提供する。</summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PageMetadataController(PageMetadataService metadata) : ControllerBase
{
    /// <summary>クエリを含まない画面パスに対応するDTOを返す。未存在・非公開は404と汎用情報を返す。</summary>
    [HttpGet("api/page-metadata")]
    public async Task<IActionResult> GetAsync([FromQuery] string path, CancellationToken cancellationToken)
    {
        var result = await metadata.GetAsync(path, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }
}
