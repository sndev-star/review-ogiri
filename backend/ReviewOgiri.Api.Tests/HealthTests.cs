using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ReviewOgiri.Api.Tests;

public class HealthTests
{
    [Fact(DisplayName = "ヘルスチェックAPIは正常応答を返す")]
    public async Task HealthEndpoint_ReturnsOk()
    {
        // 実際のAPIホストを起動し、HTTP経由で起動確認する。
        await using var application = new WebApplicationFactory<Program>();
        using var client = application.CreateClient();

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
