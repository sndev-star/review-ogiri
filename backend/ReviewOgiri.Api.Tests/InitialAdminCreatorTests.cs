using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Tests;

[Collection("AdminUsers")]
public class InitialAdminCreatorTests
{
    [Fact(DisplayName = "初期管理者はハッシュ化したパスワードで一度だけ作成される")]
    public async Task CreateAsync_CreatesHashedAdminOnlyOnce()
    {
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var connectionString = configuration.Build().GetConnectionString("TestConnection")
                    ?? throw new InvalidOperationException("TestConnection is required.");
                var connection = new NpgsqlConnectionStringBuilder(connectionString);
                // 管理者作成テストは専用DB以外に書き込まない。
                if (connection.Host != "127.0.0.1" || connection.Port != 5434 ||
                    connection.Database != "review_ogiri_test")
                    throw new InvalidOperationException("Refusing to modify a non-test database.");
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString
                });
            });
            builder.ConfigureServices(services =>
                services.AddDataProtection().UseEphemeralDataProtectionProvider());
        });

        using var scope = app.Services.CreateScope();
        var creator = scope.ServiceProvider.GetRequiredService<InitialAdminCreator>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"admin-{Guid.NewGuid():N}@example.test";
        var otherEmail = $"admin-{Guid.NewGuid():N}@example.test";
        const string password = "テスト用の長いパスワード123";

        Assert.Empty(await users.GetUsersInRoleAsync(AuthorizationPolicies.AdminRole));
        try
        {
            Assert.NotEmpty(await creator.CreateAsync(email, "初期管理者", "short"));
            Assert.Null(await users.FindByEmailAsync(email));

            Assert.Empty(await creator.CreateAsync(email, "初期管理者", password));
            var created = await users.FindByEmailAsync(email);
            Assert.NotNull(created);
            Assert.True(created.EmailConfirmed);
            Assert.True(await users.GetLockoutEnabledAsync(created));
            Assert.NotEqual(password, created.PasswordHash);
            Assert.True(await users.CheckPasswordAsync(created, password));
            Assert.True(await users.IsInRoleAsync(created, AuthorizationPolicies.AdminRole));

            var second = await creator.CreateAsync(otherEmail, "二人目", password);
            Assert.Contains(second, error => error.Contains("既に存在"));
            Assert.Null(await users.FindByEmailAsync(otherEmail));
        }
        finally
        {
            // 作成したユーザーだけをテスト専用DBから削除する。
            var created = await users.FindByEmailAsync(email);
            if (created is not null)
                Assert.True((await users.DeleteAsync(created)).Succeeded);
        }
    }
}
