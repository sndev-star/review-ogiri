using Microsoft.AspNetCore.Http;

namespace ReviewOgiri.Api.Topics;

/// <summary>管理者のお題登録フォームを受け取る。値の組み合わせはServiceで検証する。</summary>
public sealed class CreateTopicRequest
{
    public string? Name { get; set; }

    public IFormFile? Image { get; set; }

    public List<string> Tags { get; set; } = [];

    public string? ExpectedVersion { get; set; }
}
