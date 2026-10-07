using System.Security.Cryptography;
using System.Text.Json;
using ReviewOgiri.Api.Data;

namespace ReviewOgiri.Api.Topics;

public sealed record TopicEditResponse(int Id, string Name, string ImageUrl, string[] Tags, string Version, bool IsPublished)
{
    // 保存内容の指紋を比較することで、DB列を追加せず古いフォームからの上書きを防ぐ。
    internal static string VersionOf(Topic topic) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { topic.Name, topic.ImageBlobName, topic.IsPublished,
            Tags = topic.TopicTags.Select(link => link.Tag.Name).Order(StringComparer.Ordinal).ToArray() })));

    internal static TopicEditResponse From(Topic topic) => new(topic.Id, topic.Name,
        $"/api/admin/topics/{topic.Id}/image", topic.TopicTags.Select(link => link.Tag.Name).Order().ToArray(), VersionOf(topic), topic.IsPublished);
}
