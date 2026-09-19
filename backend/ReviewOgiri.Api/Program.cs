using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<ReviewOgiriDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// 明示的に実行した場合だけローカル基盤を確認し、Blobコンテナを初期化する。
if (args.Contains("--check-infrastructure"))
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Infrastructure initialization is Development only.");

    foreach (var name in new[] { "DefaultConnection", "TestConnection" })
    {
        var connectionString = builder.Configuration.GetConnectionString(name)
            ?? throw new InvalidOperationException($"Missing {name}.");
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        var expectedDb = name == "DefaultConnection" ? "review_ogiri" : "review_ogiri_test";
        if (connection.Host != "127.0.0.1" || connection.Port != 5434 || connection.Database != expectedDb)
            throw new InvalidOperationException("Expected the review-ogiri local database.");
        var options = new DbContextOptionsBuilder<ReviewOgiriDbContext>().UseNpgsql(connectionString).Options;
        await using var db = new ReviewOgiriDbContext(options);
        if (!await db.Database.CanConnectAsync())
            throw new InvalidOperationException($"Cannot connect: {name}");
        Console.WriteLine($"PostgreSQL: {expectedDb} OK");
    }

    var blobs = new BlobServiceClient(builder.Configuration["BlobStorage:ConnectionString"],
        new BlobClientOptions(BlobClientOptions.ServiceVersion.V2025_11_05));
    if (blobs.Uri.Host != "127.0.0.1" || blobs.Uri.Port != 10010)
        throw new InvalidOperationException("Expected the review-ogiri local Azurite.");
    foreach (var name in new[] { "topic-images", "topic-images-test" })
    {
        var container = blobs.GetBlobContainerClient(name);
        await container.CreateIfNotExistsAsync();
        await container.GetPropertiesAsync();
        Console.WriteLine($"Azurite: {name} OK");
    }
    return;
}

builder.Services.AddControllers();
builder.Services.AddHealthChecks();

var app = builder.Build();

// 起動確認用。DBなど外部サービスの接続確認は後続の環境設定で追加する。
app.MapHealthChecks("/health");
app.MapControllers();

app.Run();

// WebApplicationFactoryからAPIを起動できるよう公開する。
public partial class Program { }
