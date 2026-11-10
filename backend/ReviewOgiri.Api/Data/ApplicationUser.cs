using Microsoft.AspNetCore.Identity;

namespace ReviewOgiri.Api.Data;

/// <summary>Identityの認証情報と公開プロフィールを管理するユーザー。管理者判定はロールで行う。</summary>
public class ApplicationUser : IdentityUser
{
    public string DisplayName { get; set; } = string.Empty;

    public string? Biography { get; set; }

    // 既存の登録日時が不明なユーザーはnullのまま保持し、手動整理の対象外にする。
    public DateTimeOffset? RegisteredAt { get; set; }

    // 退会時は識別子を残し、認証情報・個人情報を匿名化して再ログインを防ぐ。
    public DateTimeOffset? DeletedAt { get; set; }
}
