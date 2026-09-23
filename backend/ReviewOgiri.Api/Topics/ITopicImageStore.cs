namespace ReviewOgiri.Api.Topics;

/// <summary>お題画像の保存先を抽象化し、APIテストではテスト用実装に差し替える。</summary>
public interface ITopicImageStore
{
    /// <summary>検証済み画像を保存し、DBに記録するBlob名を返す。</summary>
    /// <param name="image">保存する画像の読み取りストリーム。</param>
    /// <param name="contentType">画像のMIMEタイプ。</param>
    /// <param name="extension">検証済みの拡張子。</param>
    /// <param name="cancellationToken">保存中断用のトークン。</param>
    /// <returns>画像を参照するためのBlob名。</returns>
    Task<string> UploadAsync(Stream image, string contentType, string extension, CancellationToken cancellationToken);

    /// <summary>DB保存失敗時などに不要となった画像を削除する。</summary>
    /// <param name="blobName">削除する画像のBlob名。</param>
    /// <param name="cancellationToken">削除中断用のトークン。</param>
    /// <returns>削除処理を表すタスク。</returns>
    Task DeleteAsync(string blobName, CancellationToken cancellationToken);
}
