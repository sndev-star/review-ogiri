using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Authorization;

/// <summary>本人専用ページに必要なプロフィールと投稿件数を提供する。</summary>
[ApiController]
[Authorize]
[Route("api/mypage")]
public sealed class MyPageController(UserManager<ApplicationUser> users, ReviewOgiriDbContext db) : ControllerBase
{
    /// <summary>Cookieで認証した本人の情報を返す。未認証・退会済みは401。</summary>
    /// <param name="cancellationToken">要求の中断通知。</param>
    /// <returns>表示名、自己紹介、公開中のお題へのレビュー件数。</returns>
    [HttpGet]
    public async Task<ActionResult<MyPageResponse>> GetAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        // URLや入力のユーザーIDを信用せず、認証中の本人だけを取得する。
        var user = await users.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null) return Unauthorized();
        var count = await db.Reviews.CountAsync(review => review.AuthorId == user.Id
            && review.Topic.IsPublished && review.Topic.DeletedAt == null, cancellationToken);
        return Ok(new MyPageResponse(user.DisplayName, user.Biography, count));
    }
}

public sealed record MyPageResponse(string DisplayName, string? Biography, int ReviewCount);
