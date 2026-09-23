using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Configuration;
using ReviewOgiri.Api.Topics;

namespace ReviewOgiri.Api.Tests;

public class TopicImageStoreTests
{
    [Fact(DisplayName = "お題画像はテスト用Blobコンテナで保存・読み出し・削除できる")]
    public async Task UploadAndDelete_UseTestContainer()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets("review-ogiri-2b79ef6b-32c5-49fa-95cb-a25c9e56190a")
            .Build();
        var connectionString = configuration["BlobStorage:ConnectionString"]
            ?? throw new InvalidOperationException("Test Blob connection is missing.");
        var service = new BlobServiceClient(connectionString,
            new BlobClientOptions(BlobClientOptions.ServiceVersion.V2025_11_05));
        // 実Blobを読み書きするため、このプロジェクトのローカルAzurite以外は拒否する。
        if (service.Uri.Host != "127.0.0.1" || service.Uri.Port != 10010)
            throw new InvalidOperationException("Refusing a non-test Azurite endpoint.");

        // 開発用画像と混ざらないよう、テスト専用コンテナを使う。
        const string containerName = "topic-images-test";
        var container = service.GetBlobContainerClient(containerName);
        await container.GetPropertiesAsync();

        var store = new BlobTopicImageStore(service, containerName);
        await using var image = new MemoryStream([0x89, 0x50, 0x4e, 0x47]);
        var blobName = await store.UploadAsync(image, "image/png", ".png", CancellationToken.None);
        try
        {
            var properties = await container.GetBlobClient(blobName).GetPropertiesAsync();
            Assert.Equal("image/png", properties.Value.ContentType);
            await using var downloaded = await store.OpenReadAsync(blobName, CancellationToken.None);
            Assert.NotNull(downloaded);
            await using var content = new MemoryStream();
            await downloaded.CopyToAsync(content);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4e, 0x47 }, content.ToArray());
        }
        finally
        {
            await store.DeleteAsync(blobName, CancellationToken.None);
        }

        Assert.False((await container.GetBlobClient(blobName).ExistsAsync()).Value);
        Assert.Null(await store.OpenReadAsync(blobName, CancellationToken.None));
    }
}
