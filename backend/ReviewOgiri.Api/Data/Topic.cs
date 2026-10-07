namespace ReviewOgiri.Api.Data;

/// <summary>管理者が登録するレビュー対象。</summary>
public class Topic
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    // 画像本体はBlob Storageに置き、DBには参照に必要な保存名だけを持つ。
    public string ImageBlobName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    // 非公開でも関連データは保持し、管理画面から再公開できる。
    public bool IsPublished { get; set; }

    // 削除後も参照関係を保てるよう、行を消さずに公開対象から外す。
    public DateTimeOffset? DeletedAt { get; set; }

    public ICollection<TopicTag> TopicTags { get; set; } = [];
}
