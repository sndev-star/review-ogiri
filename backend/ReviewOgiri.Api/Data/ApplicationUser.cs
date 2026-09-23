using Microsoft.AspNetCore.Identity;

namespace ReviewOgiri.Api.Data;

/// <summary>Identityの認証情報と公開プロフィールを管理するユーザー。管理者判定はロールで行う。</summary>
public class ApplicationUser : IdentityUser
{
    public string DisplayName { get; set; } = string.Empty;

    public string? Biography { get; set; }

    // 退会状態を記録するための列。退会時の削除処理は今後実装する。
    public DateTimeOffset? DeletedAt { get; set; }
}
