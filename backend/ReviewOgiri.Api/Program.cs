using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ReviewOgiri.Api.Authorization;
using ReviewOgiri.Api.Data;
using ReviewOgiri.Api.Topics;
using ReviewOgiri.Api.Reviews;
using System.Threading.RateLimiting;
using ReviewOgiri.Api.Sharing;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<ReviewOgiriDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// Identityのユーザー情報とロールをEF Coreへ保存し、メール確認済みのユーザーだけログインさせる。
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedEmail = true;
        options.Password.RequiredLength = 8;
        options.Password.RequiredUniqueChars = 1;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName;
    })
    .AddEntityFrameworkStores<ReviewOgiriDbContext>()
    .AddDefaultTokenProviders()
    .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName);

builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(24));
builder.Services.Configure<PasswordResetTokenOptions>(options =>
    options.TokenLifespan = TimeSpan.FromMinutes(PasswordResetTokenProvider.ValidityMinutes));
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ConfirmationCooldown>();
builder.Services.AddHttpClient<ConfirmationEmailSender>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<RegistrationService>();
builder.Services.AddScoped<UnconfirmedAccountCleanup>();
builder.Services.AddScoped<PasswordResetService>();
builder.Services.AddScoped<AccountService>();
// 退会・パスワード変更・再設定前のCookieを、次のアクセスで無効にする。
builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
// 登録・確認・再設定の大量リクエストをIP単位で抑える。プロキシを導入する際は転送元の設定を見直す。
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // ゲストにはアカウント単位の制限が使えないため、接続元IPごとに1分5回まで（失敗も含む）に制限する。
    // IPはDBへ保存しない。転送ヘッダーを直接信用せず、サーバーが認識した接続元を使う。
    options.AddPolicy("guest-review", context => context.User.Identity?.IsAuthenticated == true
        ? RateLimitPartition.GetNoLimiter<string>("member")
        : RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("account", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("registration", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "review-ogiri.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
    // APIではHTMLのログインページにリダイレクトせず、HTTPステータスを返す。
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});

// Cookieで認証する更新APIは、同一サイトから取得したトークンをヘッダーでも要求する。
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});

// AdminロールはDB上のユーザーとロールの関連で判定する。一般ユーザーに管理者フラグは持たせない。
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AuthorizationPolicies.AdminOnly, policy =>
        policy.RequireAuthenticatedUser().RequireRole(AuthorizationPolicies.AdminRole));

builder.Services.AddSingleton(_ => new BlobServiceClient(
    builder.Configuration["BlobStorage:ConnectionString"],
    new BlobClientOptions(BlobClientOptions.ServiceVersion.V2025_11_05)));
// お題画像の保存先はService経由にし、HTTPテストでは実Blobへの書き込みを避ける。
builder.Services.AddScoped<ITopicImageStore>(provider =>
    new BlobTopicImageStore(provider.GetRequiredService<BlobServiceClient>(), "topic-images"));
builder.Services.AddScoped<TopicCreationService>();
builder.Services.AddScoped<TopicDeletionService>();
builder.Services.AddScoped<ReviewCreationService>();
builder.Services.AddScoped<ReviewUpdateService>();
builder.Services.AddScoped<ReviewDeletionService>();
builder.Services.AddScoped<ReviewHelpfulVoteService>();
builder.Services.AddScoped<ReviewModerationService>();
builder.Services.AddScoped<InitialAdminCreator>();
builder.Services.AddScoped<PageMetadataService>();
builder.Services.AddSingleton<SiteHtmlService>();

// 通常起動やテスト実行でDB・Blobを初期化しないよう、専用引数と開発環境に限定する。
if (args.Contains("--check-infrastructure"))
{
    if (args.Length != 1)
        throw new ArgumentException("--check-infrastructure must be specified alone.");
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Infrastructure initialization is Development only.");

    // 接続先を固定してから接続確認し、別プロジェクトのDBに触れないようにする。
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

// ValidateAntiForgeryTokenフィルターはMVCのViewFeaturesが提供するため、Controllerとともに登録する。
builder.Services.AddControllersWithViews();
builder.Services.AddHealthChecks();

var app = builder.Build();

// 初期管理者は運営者がサーバーの対話型端末から作成し、HTTPには公開しない。
if (args.Contains("--create-initial-admin"))
{
    if (args.Length != 1)
    {
        Console.Error.WriteLine("--create-initial-admin は単独で指定してください。");
        Environment.ExitCode = 1;
        return;
    }

    Environment.ExitCode = await InitialAdminCommand.RunAsync(app.Services, app.Configuration);
    return;
}

// index.htmlは必ずメタ情報を埋め込んで返す。静的配信は画像・CSS・JSだけを担当する。
var siteFiles = app.Services.GetRequiredService<SiteHtmlService>();
if (Directory.Exists(siteFiles.RootPath))
{
    var provider = new PhysicalFileProvider(siteFiles.RootPath);
    app.Lifetime.ApplicationStopped.Register(provider.Dispose);
    app.UseWhen(context => context.Request.Path != "/index.html", branch =>
        branch.UseStaticFiles(new StaticFileOptions { FileProvider = provider }));
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// 起動確認用。ここではDB・Blobの状態まで検証しない。
app.MapHealthChecks("/health");
app.MapControllers();
app.MapSitePages();

app.Run();

// WebApplicationFactoryからAPIを起動できるよう公開する。
public partial class Program { }
