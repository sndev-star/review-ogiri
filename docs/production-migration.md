# 本番DBへの初回Migration

## 現在の状態

2026年11月13日：ユーザーが管理用pgAdminから本番の`review_ogiri`へ初回適用SQLを実行。提供された画面で8件すべてのMigration履歴（最終`20261110152832_AddUserRegisteredAt`）と正常終了を確認し、本番適用済みとした。適用前にDB名・管理用ユーザー・TLS有効・public内オブジェクト0件、Azureのバックアップ保持期間14日と当日分の完了済み自動バックアップも画面で確認した。続く提供画面で、アプリ用ユーザー`review_ogiri_app`の14テーブルすべてのSELECT・INSERT・UPDATE・DELETE、6シーケンスすべてのUSAGEが有効であることも確認した。本番Migrationと権限の事後確認は完了。配置後は公開URLのヘルスチェック・お題一覧HTML・公開お題APIのHTTP 200を確認済み。認証・投稿・画像・メールなどの実操作は未確認。

生成物はGit対象外の`artifacts/migrations/review-ogiri-production-initial.sql`にある。これは空DB専用の初回SQLであり、適用済みの本番DBへ再実行しない。今後は適用済みMigrationからの差分SQLを別途生成・確認する。

対象はAzure PostgreSQLサーバー`psql-personal-apps-prod-japaneast-01.postgres.database.azure.com`内の`review_ogiri`。Migrationは管理用ユーザー`crm_server_admin`で行い、アプリ用の`review_ogiri_app`では実行しない。接続パスワード・接続文字列はこの文書やSQLへ保存しない。既存のご依頼手帳のDB・ユーザー・設定は変更しない。

## 適用前の確認

1. pgAdminで上記Azureサーバーの管理用接続配下にある`review_ogiri`のQuery Toolを開く。SSLは設定済みの`verify-full`とルート証明書を使う。
2. 下の読み取りSQLでDB名・管理者・TLS・既存テーブルを確認する。テーブル等がある場合は初回用SQLを実行せず、適用済みMigrationとデータを調べて適用範囲を決め直す。
3. Azure Portalで共有PostgreSQLサーバーの自動バックアップ保持期間14日と、復元可能な時点を確認する。DBにデータがある場合は、対象DBの追加バックアップと影響確認を先に行う。共有サーバーの復元時にご依頼手帳の運用へ影響させない復旧手順を確認する。

```sql
SELECT current_database() AS database_name,
       current_user AS login_user,
       (SELECT ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid()) AS tls;

SELECT n.nspname AS schema_name, c.relname AS object_name, c.relkind
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm', 'S', 'f')
ORDER BY c.relname;
```

初回用SQLの前提は`review_ogiri`・`crm_server_admin`・TLS有効・2番目の結果0行。読み取り結果だけでホスト名までは証明できないため、pgAdminの接続先が上記Azureサーバーであることも確認する。

## SQLの生成とローカル検証

CLIを一時フォルダーへ導入し、0から`20261110152832_AddUserRegisteredAt`までの8件を生成した。アプリのパッケージや適用済みMigrationは変更していない。

```powershell
dotnet tool install dotnet-ef --version 10.0.10 --tool-path ./.tmp/dotnet-tools
./.tmp/dotnet-tools/dotnet-ef.exe migrations script 0 20261110152832_AddUserRegisteredAt --no-transactions --project ./backend/ReviewOgiri.Api --configuration Release --output ./artifacts/migrations/review-ogiri-initial-body.sql
```

生成した本文へ、単一トランザクション、接続先DB・管理用ユーザー・TLS・空DBのガード、適用後の履歴確認を付けたものが`review-ogiri-production-initial.sql`。`search_path`を`public`に固定し、ロック待ちを10秒、SQL実行を120秒に制限する。生成コマンドだけではガードは付かないため、本文ファイルを本番へ直接適用しない。

`--idempotent`によるSQLは、既存の連番化Migrationにある`SELECT setval(...)`がPL/pgSQLのDO内でエラーになることをテスト専用DBで確認した。適用済みMigrationを変更せず、初回用の通常SQLを使用する。完成SQLは既存テーブルやシーケンスがあると変更前に拒否するため、成功後に再実行しない。

通常SQL本文は、`127.0.0.1:5434 / review_ogiri_test`の専用コンテナへ接続し、DB名・実行ユーザーのガード後に一時スキーマで実行した。Migration 8件、テーブル14個、管理者ロール1件、ユーザー0件を確認し、トランザクション全体をロールバックした。開発DB・本番DBへのテスト書き込みは行っていない。

## 適用と適用後の確認

適用前の確認が揃ってから、管理用Query Toolで`artifacts/migrations/review-ogiri-production-initial.sql`を開き、SQL全体を実行する。一部の選択実行はガードやトランザクションを外すため行わない。既存のお題IDを変換するMigrationが含まれるが、この初回用SQLは空DBだけを許可する。データのあるDBへ転用しない。

エラー時は`ROLLBACK;`して中止し、途中を飛ばして実行しない。成功時は`COMMIT`と8件の履歴を確認する。ユーザー・お題は投入せず、管理者アカウントは配置後に専用コマンドで別途作成する。

適用後、管理用接続でテーブル所有者とアプリ用ユーザーの権限を確認する。権限設定は先行作業の`crm_server_admin`の既定権限に依存するため、Migration成功だけでアプリの接続・操作成功とは扱わない。

```sql
SELECT "MigrationId", "ProductVersion"
FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";

SELECT c.relname,
       pg_get_userbyid(c.relowner) AS owner,
       has_table_privilege('review_ogiri_app', c.oid, 'SELECT') AS can_select,
       has_table_privilege('review_ogiri_app', c.oid, 'INSERT') AS can_insert,
       has_table_privilege('review_ogiri_app', c.oid, 'UPDATE') AS can_update,
       has_table_privilege('review_ogiri_app', c.oid, 'DELETE') AS can_delete
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind = 'r' ORDER BY c.relname;

SELECT c.relname,
       has_sequence_privilege('review_ogiri_app', c.oid, 'USAGE') AS can_use_sequence
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind = 'S' ORDER BY c.relname;
```

EF Coreの[本番適用方針](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)と、Azure PostgreSQLの[バックアップ・復元](https://learn.microsoft.com/en-us/azure/postgresql/backup-restore/concepts-backup-restore)も参照する。本番の実際の接続・履歴・バックアップ設定が未確認の間は、適用済みと記録しない。
