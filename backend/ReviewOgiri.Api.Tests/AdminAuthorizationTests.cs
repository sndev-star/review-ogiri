using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ReviewOgiri.Api.Authorization;

namespace ReviewOgiri.Api.Tests;

public class AdminAuthorizationTests
{
    [Fact(DisplayName = "管理者ポリシーはログイン済み管理者だけを許可する")]
    public async Task AdminPolicy_AllowsOnlyAuthenticatedAdmin()
    {
        await using var application = new WebApplicationFactory<Program>();
        using var scope = application.Services.CreateScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();

        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        var member = new ClaimsPrincipal(new ClaimsIdentity([], "Test"));
        var admin = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, AuthorizationPolicies.AdminRole)], "Test"));

        Assert.False((await authorization.AuthorizeAsync(anonymous, AuthorizationPolicies.AdminOnly)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(member, AuthorizationPolicies.AdminOnly)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(admin, AuthorizationPolicies.AdminOnly)).Succeeded);
    }
}
