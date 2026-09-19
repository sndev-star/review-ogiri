# ローカルのDB・画像保存基盤

Docker Desktop起動後、リポジトリ直下で実行します。

```powershell
./scripts/Initialize-LocalSecrets.ps1
docker compose up -d --wait
dotnet run --project ./backend/ReviewOgiri.Api --launch-profile http -- --check-infrastructure
```

初回スクリプトでパスワードとAzuriteキーを生成し、`.env`と.NET User Secretsへ登録します。再実行時は`.env`の値を再利用します。User Secretsはユーザーフォルダ内の暗号化されていない開発用設定です。`.env`も含めGitには登録しません。

| 用途 | 接続先・名前 |
| --- | --- |
| PostgreSQL | 127.0.0.1:5434 |
| 開発DB / テストDB | review_ogiri / review_ogiri_test |
| ローカル専用DBユーザー | review_ogiri_user |
| Azurite Blob | 127.0.0.1:10010 |
| 開発 / テスト用Blobコンテナ | topic-images / topic-images-test |

PostgreSQLユーザーはローカルコンテナ内の管理者です。本番には専用の最小権限ユーザーを用意します。両サービスはlocalhost限定で公開し、VolumeはComposeプロジェクト名review-ogiriで既存サービスから分離します。

接続確認コマンドは両DBへの接続と非公開Blobコンテナの作成・プロパティ取得を行い、APIを起動せず終了します。業務テーブルやMigrationはまだありません。通常の`/health`はAPIの起動確認のみです。

停止は`docker compose stop`、再開は`docker compose start`です。`docker compose down`では保存データが残ります。`docker compose down -v`は保存データも削除するため、通常は使用しません。既存Volumeのパスワードは`.env`を書き換えるだけでは変更できません。
