using System.Net.Http.Headers;

namespace ReviewOgiri.Api.Authorization;

/// <summary>設定されたサイトURLで認証用リンクを組み立て、Resendに送信する。</summary>
public sealed class ConfirmationEmailSender(HttpClient client, IConfiguration configuration,
    IWebHostEnvironment environment, ILogger<ConfirmationEmailSender> logger)
{
    private readonly string? apiKey = configuration["Resend:ApiKey"];
    private readonly string? from = configuration["Resend:From"];
    private readonly Uri? siteUrl = ReadSiteUrl(configuration["Resend:SiteUrl"], environment);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(apiKey) && !string.IsNullOrWhiteSpace(from) && siteUrl is not null;
    public bool AllowsLocalLink => string.IsNullOrWhiteSpace(apiKey);

    /// <summary>確認メールを送信する。通信失敗やResendの拒否時はfalseを返す。</summary>
    public Task<bool> SendAsync(string email, string relativeLink, CancellationToken cancellationToken) =>
        SendLinkAsync(email, relativeLink, "メールアドレスの確認｜参考になった？",
            "「参考になった？」へのご登録ありがとうございます。次のリンクを開いてメールアドレスを確認してください。",
            "24時間", cancellationToken);

    /// <summary>パスワード再設定リンクを送信する。通信失敗やResendの拒否時はfalseを返す。</summary>
    public Task<bool> SendPasswordResetAsync(string email, string relativeLink, CancellationToken cancellationToken) =>
        SendLinkAsync(email, relativeLink, "パスワードの再設定｜参考になった？",
            "次のリンクを開いて「参考になった？」のパスワードを再設定してください。",
            $"{PasswordResetTokenProvider.ValidityMinutes}分", cancellationToken);

    private async Task<bool> SendLinkAsync(string email, string relativeLink, string subject, string introduction,
        string validity, CancellationToken cancellationToken)
    {
        var link = new Uri(siteUrl!, relativeLink);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.UserAgent.ParseAdd("review-ogiri/1.0");
        request.Content = JsonContent.Create(new
        {
            from,
            to = new[] { email },
            subject,
            text = $"{introduction}\n\n{link.AbsoluteUri}\n\nリンクの有効期限は{validity}です。お心当たりがない場合は、このメールを破棄してください。"
        });
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.IsSuccessStatusCode) return true;
            // 応答本文には宛先などが含まれ得るため、ログには状態コードだけを残す。
            logger.LogWarning("Resendの認証メール送信に失敗しました。HTTP {StatusCode}", (int)response.StatusCode);
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("認証メールの送信時にResendへ接続できませんでした。");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Resendへの認証メール送信がタイムアウトしました。");
        }
        return false;
    }

    private static Uri? ReadSiteUrl(string? value, IWebHostEnvironment environment)
    {
        // リクエストのHostからURLを作ると、トークンを第三者のサイトに送らせる余地が生じる。
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 ||
            uri.AbsolutePath != "/" || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return null;
        return uri.Scheme == Uri.UriSchemeHttps ||
            (environment.IsDevelopment() && uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp) ? uri : null;
    }
}
