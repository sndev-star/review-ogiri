# 参考になった？ / review-ogiri

「レビューされないものを、レビューするサイト」。月曜日、二度寝、重力など、普段はレビュー対象にならないものに星評価と文章を投稿し、レビューそのものの面白さを楽しむWebサービスです。

## 現在の状態

管理者によるお題登録・公開画面と、一般ユーザーの登録・ローカルでのメール確認まで実装した段階です。

- ASP.NET Core Web APIとReactのお題一覧・詳細画面
- APIの起動確認用`/health`とxUnitテスト19件
- PostgreSQLの開発用・テスト用DB、EF Coreの接続基盤
- ASP.NET Core Identityのユーザー・管理者ロールとDB Migration（ローカル開発DB・テストDBに適用済み）
- 初期管理者を対話型端末から一度だけ作成する専用コマンド
- Cookieログイン・ログアウトAPIとログイン画面、偽装送信対策
- お題・タグのEntityとDB Migration（ローカル開発DB・テストDBに適用済み）
- お題IDをDBで自動採番する整数へ移行。既存のお題とタグの関連を保持（ローカル開発DB・テストDBに適用済み）
- 管理者専用のお題登録API（お題名・画像・タグの検証、重複防止）
- 管理者専用のお題登録画面と、登録結果を確認する管理一覧の入口
- 公開中のお題の一覧・詳細・画像取得APIと、一覧・詳細画面
- Azuriteの開発用・テスト用Blobコンテナ
- User Secretsによる接続情報管理
- Vitest・React Testing Libraryの画面テスト16件

実際の確認メール送信、お題の編集・削除と管理一覧の全機能、レビュー投稿・閲覧、リアクションは未実装です。利用規約・プライバシーポリシーはリンク先のみ用意し、本文は後日追加します。本番向けのReact同梱配信、GitHub Actionsも未設定です。

## 技術構成

| 分野 | 技術 |
| --- | --- |
| バックエンド | C# / ASP.NET Core Web API / .NET 10 |
| フロントエンド | React 19 / TypeScript / Vite / React Router |
| データベース | PostgreSQL 18 / Entity Framework Core / Npgsql |
| 画像保存 | Azure Blob Storage SDK / ローカルはAzurite |
| テスト | xUnit / WebApplicationFactory / Vitest / React Testing Library |
| 開発環境 | Docker Compose / Node.js / npm / Git |
| 今後導入 | 確認メール送信 / GitHub / GitHub Actions |

本番はAzure App ServiceとAzure Database for PostgreSQLを利用し、Reactのビルド成果物をASP.NET Coreから配信する方針です。本番環境の設定・デプロイは未実施です。

## 必要な環境

- .NET 10 SDK（構築時は10.0.302）
- Node.js 24 / npm
- Docker Desktop（Linuxコンテナ）/ Docker Compose
- Git

## 初回セットアップ

Docker Desktopを起動し、このリポジトリのルートでPowerShellから実行します。

```powershell
dotnet restore ReviewOgiri.slnx
npm --prefix ./frontend ci
./scripts/Initialize-LocalSecrets.ps1
docker compose up -d --wait
dotnet run --project ./backend/ReviewOgiri.Api --launch-profile http -- --check-infrastructure
```

初期化スクリプトはローカル用の秘密情報を生成して`.env`とUser Secretsへ登録します。再実行時は既存の`.env`を使用します。接続確認コマンドは両DBへの接続とBlobコンテナの作成・取得を行って終了します。Migrationは自動適用しません。

詳細は[ローカル開発ガイド](docs/local-development.md)を参照してください。

現在の進捗と次の作業は[開発状況](docs/development-status.md)を参照してください。

## 日常の起動・停止

DB・画像保存基盤を起動します。

```powershell
docker compose up -d --wait
```

ターミナル1でAPIを起動します。

```powershell
dotnet run --project ./backend/ReviewOgiri.Api --launch-profile http
```

ターミナル2でフロントエンドを起動します。

```powershell
npm --prefix ./frontend run dev
```

- お題一覧：http://localhost:5174/topics
- ログイン：http://localhost:5174/login
- 新規登録：http://localhost:5174/register
- お題管理：http://localhost:5174/admin/topics （管理者のみ）
- API起動確認：http://localhost:5275/health （`Healthy`が正常。DB・Azuriteの正常性は確認しません）

お題一覧・詳細画面はAPIからDB・Azuriteのお題情報と画像を取得します。画面を確認する際はDockerとAPIも起動してください。`/health`はDB・Azuriteの状態を確認しません。

API・フロントエンドは各ターミナルで`Ctrl+C`、Dockerは`docker compose stop`で停止します。

## ビルド・検証

リポジトリのルートで実行します。

```powershell
dotnet build ReviewOgiri.slnx
dotnet test ReviewOgiri.slnx
npm --prefix ./frontend run build
npm --prefix ./frontend run lint
npm --prefix ./frontend test
```

バックエンドテストはテスト専用DBとAzuriteのテスト用Blobコンテナを使用するため、`docker compose up -d --wait`で両方を起動してから実行します。APIのHTTPテストでは画像保存先をテスト用実装に置き換え、画像保存のテストでは`topic-images-test`だけを使用します。

## 管理者のお題登録API

`POST /api/admin/topics`は管理者権限を持つログインユーザー専用です。`multipart/form-data`で`Name`（必須・最大50文字）、`Image`（必須・JPG/PNG/WebP・5MB以下）、`Tags`（任意・同じキーを繰り返して最大5個）を送ります。成功時は`201`とお題ID、入力不備は`400`、同名のお題は`409`を返します。画像は非公開の`topic-images` Blobコンテナに保存します。Cookie認証を使うため、先に`GET /api/auth/csrf`で取得したトークンを`X-CSRF-TOKEN`ヘッダーに指定します。

管理者でログインするとヘッダーの「管理画面」から`/admin/topics`へ進み、「お題を新規登録」で`/admin/topics/new`を開けます。お題名、画像、任意のタグを入力すると、画像の4:3プレビューと項目別のエラーを確認できます。登録後は管理一覧へ戻り、新着のお題を確認できます。管理一覧は現時点では公開中のお題を表示する最小構成で、編集・削除の操作は未実装です。初期管理者の作成手順は[ローカル開発ガイド](docs/local-development.md#初期管理者の作成)を参照してください。

## ログイン

`/login`から、メール確認済みのユーザーがログインできます。初期管理者は専用コマンドで作成し、メール確認済みとして登録します。`POST /api/auth/login`は成功時にHTTP OnlyのCookieを発行し、認証失敗時は`401`を返します。`GET /api/auth/me`で現在のユーザーを取得し、`POST /api/auth/logout`でログアウトします。ログインとログアウトにも`GET /api/auth/csrf`のトークンが必要です。パスワードの誤入力はIdentityのロックアウトに記録します。

## 一般ユーザーの新規登録とメール確認

`/register`でユーザー名（前後の空白を除き1〜30文字・重複可）、メールアドレス（重複不可・大文字小文字を区別しない）、パスワード（8〜64文字・文字種の条件なし）と確認欄、規約への同意を入力します。項目別エラー、パスワード表示切り替え、二重送信防止に対応しています。利用規約・プライバシーポリシーは`/terms`・`/privacy`の空ページへリンクします。

現段階ではメールを送信しません。APIがDevelopment環境でlocalhost向けに動作している場合だけ、新規登録後の`/verify-email`にローカル開発用の確認リンクを表示します。リンクを開いて確認が成功すると、ログインできるようになります。確認だけでは自動ログインしません。実際にメールを受け取れるかは未検証です。

確認リンクはIdentityの標準トークンを使い、24時間有効・一度だけ使用できます。再発行は同じアドレスで60秒間隔に制限し、再発行すると以前のリンクは無効になります。間隔の管理はAPIプロセス内のキャッシュなので、API再起動時にはリセットされます。未確認のユーザーが正しいパスワードでログインした場合、確認が必要な案内と再発行へのリンクを表示します。

`POST /api/auth/register`、`POST /api/auth/resend-confirmation`、`POST /api/auth/confirm-email`はCSRFトークンが必要です。登録・再発行・確認の合計でIPごとに1分10回に制限します。確認トークンはURLのフラグメントで受け取り、POST本文で送って履歴から除きます。本番環境や外部ホスト向けの登録・再発行は、メール送信基盤が未設定のため`503`を返し、ユーザーの新規保存や確認URLの公開は行いません。

## 公開中のお題を閲覧

`GET /api/topics?page=1`は公開中のお題と登録済みタグを新着順・24件ずつ返します。`GET /api/topics/{id}`はお題名・タグなどの詳細、`GET /api/topics/{id}/image`は非公開Blobコンテナ内の画像を返します。削除済みのお題は一覧・詳細・画像から除外します。ログインは不要です。

フロントエンドの`/topics`と`/topics/{id}`がこれらのAPIを使用します。開発サーバーでは`/api`をローカルAPIへ転送します。レビュー機能が未実装の間は、平均評価を未評価、レビュー件数を0件として表示し、レビュー投稿ボタンは利用不可にしています。

お題一覧のカードでは、お題名の下に登録済みタグを詳細画面と同じ`#タグ名`の形式で表示します。タグがない場合は表示を省略し、画面幅に収まらない場合は折り返します。

お題IDはDBが自動採番する正の整数で、詳細画面のURLは`/topics/1`の形式です。登録APIと一覧・詳細APIもIDをJSONの数値で返します。既存のお題は登録日時順で連番へ移行し、お題名・画像・タグ・削除状態を保持します。旧UUID形式のURLは利用できません。登録失敗や削除によって番号に欠番が生じる場合があります。

## ディレクトリ構成

```text
backend/ReviewOgiri.Api/        API・DB接続基盤
backend/ReviewOgiri.Api.Tests/  バックエンドテスト
frontend/                      Reactのお題一覧・詳細・登録画面
docker/postgres/init/          初回DB初期化SQL
scripts/                       ローカル設定用スクリプト
docs/                          開発ドキュメント
compose.yaml                   PostgreSQL・Azurite
ReviewOgiri.slnx                .NETソリューション
```

## 開発方針と仕様

MVPでは管理者がお題を管理し、一般ユーザーはレビューの閲覧・投稿・本人による編集と「参考になった」リアクションを行います。検索や高度な推薦より、レビューの読みやすさ・投稿しやすさを優先します。

- [サイト概要（Notion・閲覧権限が必要）](https://app.notion.com/p/3e06db1c33fc810bbf67f67f4f1f5f51)
- [MVPのデータ関係と制約](docs/data-model.md)
- [開発ルール](AGENTS.md)

秘密情報はGitへ登録しません。User Secretsは暗号化保管ではなく開発用の設定保存機能です。本番では環境変数などで別途管理します。
