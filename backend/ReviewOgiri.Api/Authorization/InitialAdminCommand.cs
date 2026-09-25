using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ReviewOgiri.Api.Authorization;

/// <summary>Webに公開せず、対話型端末から初期管理者を登録する。</summary>
public static class InitialAdminCommand
{
    /// <summary>接続先とメールアドレスを確認して初期管理者を作る。失敗時は終了コード1を返す。</summary>
    /// <param name="services">Identityを登録したアプリケーションのサービス。</param>
    /// <param name="configuration">DB接続先の設定。</param>
    /// <returns>成功時0、入力・保存失敗時1。</returns>
    public static async Task<int> RunAsync(IServiceProvider services, IConfiguration configuration)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            Console.Error.WriteLine("対話型端末で実行してください。パスワードのパイプ入力は受け付けません。");
            return 1;
        }

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.Error.WriteLine("DefaultConnectionが設定されていません。");
            return 1;
        }

        var connection = new NpgsqlConnectionStringBuilder(connectionString);
        Console.WriteLine($"接続先: {connection.Host}:{connection.Port} / {connection.Database}");
        Console.Write("確認のためDB名を入力してください: ");
        if (Console.ReadLine() != connection.Database)
        {
            Console.Error.WriteLine("DB名が一致しないため中止しました。");
            return 1;
        }

        Console.Write("管理者メールアドレス: ");
        var email = Console.ReadLine() ?? string.Empty;
        Console.Write("表示名: ");
        var displayName = Console.ReadLine() ?? string.Empty;
        Console.Write("このメールアドレスを管理していることを確認済みですか？ [y/N]: ");
        if (!string.Equals(Console.ReadLine(), "y", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("メールアドレスの確認が必要です。中止しました。");
            return 1;
        }

        Console.Write("パスワード（入力は表示されません）: ");
        var password = ReadPassword();
        Console.Write("パスワード確認: ");
        var confirmation = ReadPassword();
        if (password != confirmation)
        {
            Console.Error.WriteLine("パスワードが一致しません。中止しました。");
            return 1;
        }

        try
        {
            using var scope = services.CreateScope();
            var errors = await scope.ServiceProvider.GetRequiredService<InitialAdminCreator>()
                .CreateAsync(email, displayName, password);
            if (errors.Length > 0)
            {
                foreach (var error in errors)
                    Console.Error.WriteLine(error);
                return 1;
            }

            Console.WriteLine("初期管理者を作成しました。");
            return 0;
        }
        catch (Exception)
        {
            // DB例外に接続情報などが含まれる可能性があるため、端末へは詳細を出さない。
            Console.Error.WriteLine("初期管理者の作成に失敗しました。DB接続とMigrationを確認してください。");
            return 1;
        }
    }

    private static string ReadPassword()
    {
        var password = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return password.ToString();
            }
            if (key.Key == ConsoleKey.Backspace && password.Length > 0)
                password.Length--;
            else if (!char.IsControl(key.KeyChar))
                password.Append(key.KeyChar);
        }
    }
}
