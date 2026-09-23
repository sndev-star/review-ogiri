using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure;

namespace ReviewOgiri.Api.Topics;

/// <summary>お題画像のBlob保存と後片付けを担当する。</summary>
public sealed class BlobTopicImageStore(BlobServiceClient blobServiceClient, string containerName) : ITopicImageStore
{
    private readonly BlobContainerClient _container = blobServiceClient.GetBlobContainerClient(containerName);

    /// <summary>画像を一意な名前で保存する。</summary>
    /// <param name="image">検証済み画像の読み取りストリーム。</param>
    /// <param name="contentType">保存する画像のMIMEタイプ。</param>
    /// <param name="extension">検証済みの拡張子。</param>
    /// <param name="cancellationToken">アップロード中断用のトークン。</param>
    /// <returns>DBから画像を参照するためのBlob名。</returns>
    public async Task<string> UploadAsync(Stream image, string contentType, string extension,
        CancellationToken cancellationToken)
    {
        var blobName = $"{Guid.NewGuid():N}{extension}";
        var blob = _container.GetBlobClient(blobName);
        await blob.UploadAsync(image, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType }
        }, cancellationToken);
        return blobName;
    }

    /// <summary>DB保存に失敗した画像を削除する。</summary>
    /// <param name="blobName">削除する画像のBlob名。</param>
    /// <param name="cancellationToken">削除中断用のトークン。</param>
    /// <returns>削除完了。画像が既に存在しない場合も成功扱いにする。</returns>
    public async Task DeleteAsync(string blobName, CancellationToken cancellationToken)
    {
        await _container.GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);
    }

    /// <summary>公開APIへ渡す画像ストリームを開く。</summary>
    /// <param name="blobName">保存済み画像のBlob名。</param>
    /// <param name="cancellationToken">読み出し中断用のトークン。</param>
    /// <returns>画像ストリーム。画像が既に削除されていればnull。</returns>
    public async Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken)
    {
        try
        {
            var download = await _container.GetBlobClient(blobName)
                .DownloadStreamingAsync(cancellationToken: cancellationToken);
            return download.Value.Content;
        }
        catch (RequestFailedException exception) when (exception.Status == StatusCodes.Status404NotFound)
        {
            return null;
        }
    }
}
