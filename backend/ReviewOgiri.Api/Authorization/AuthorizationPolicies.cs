namespace ReviewOgiri.Api.Authorization;

/// <summary>APIで共通して使う権限ポリシー名。</summary>
public static class AuthorizationPolicies
{
    public const string AdminOnly = "AdminOnly";
    public const string AdminRole = "Admin";
}
