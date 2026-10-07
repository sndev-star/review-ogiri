using Microsoft.AspNetCore.Http;

namespace ReviewOgiri.Api.Topics;

/// <summary>管理者のお題登録・編集フォームを受け取る。公開状態の省略は非公開とし、値の組み合わせはServiceで検証する。</summary>
public sealed class CreateTopicRequest
{
    public string? Name { get; set; }

    public IFormFile? Image { get; set; }

    public List<string> Tags { get; set; } = [];

    public string? ExpectedVersion { get; set; }
    public bool IsPublished { get; set; }
}
