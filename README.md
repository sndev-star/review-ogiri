# 参考になった？ / review-ogiri

「レビューされないものを、レビューするサイト」。月曜日、二度寝、重力など、普段はレビュー対象にならないものに星評価と文章を投稿し、レビューそのものの面白さを楽しむWebサービスです。

## 現在の状態

管理者によるお題登録・公開画面と、一般ユーザーの登録・ローカルでのメール確認、レビュー投稿と個別レビュー閲覧まで実装した段階です。

- ASP.NET Core Web APIとReactのお題一覧・詳細画面
- APIの起動確認用`/health`とxUnitテスト32件
- PostgreSQLの開発用・テスト用DB、EF Coreの接続基盤
- ASP.NET Core Identityのユーザー・管理者ロールとDB Migration（ローカル開発DB・テストDBに適用済み）
- 初期管理者を対話型端末から一度だけ作成する専用コマンド
- Cookieログイン・ログアウトAPIとログイン画面、偽装送信対策
- お題・タグのEntityとDB Migration（ローカル開発DB・テストDBに適用済み）
- お題IDをDBで自動採番する整数へ移行。既存のお題とタグの関連を保持（ローカル開発DB・テストDBに適用済み）
- 管理者専用のお題登録API（お題名・画像・タグの検証、重複防止）
- 管理者専用のお題登録画面と、登録結果を確認する管理一覧の入口
- 公開中のお題の一覧・詳細・画像取得APIと、一覧・詳細画面
- レビューのEntity・DB制約・Migration（ローカル開発DB・テストDBに適用済み）
- ログインユーザーのレビュー投稿API・画面（入力検証、CSRF、公開中のお題への投稿、重複防止、離脱確認）
- レビュー詳細取得API・画面と本人の投稿確認API
- お題別のレビュー一覧API・画面（新着順・6件ずつ）とお題詳細の平均評価・件数
- Azuriteの開発用・テスト用Blobコンテナ
- User Secretsによる接続情報管理
- Vitest・React Testing Libraryの画面テスト34件

実際の確認メール送信、お題の編集・削除と管理一覧の全機能、レビュー編集・削除機能、お題一覧の集計表示、リアクションは未実装です。レビュー詳細は本文を読む最小構成で、他のレビューのランダム表示などは今後追加します。利用規約・プライバシーポリシーはリンク先のみ用意し、本文は後日追加します。本番向けのReact同梱配信、GitHub Actionsも未設定です。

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

フロントエンドの`/topics`と`/topics/{id}`がこれらのAPIを使用します。開発サーバーでは`/api`をローカルAPIへ転送します。レビュー投稿ボタンから投稿画面へ進めます。未ログインの場合はログイン後に投稿画面へ戻ります。お題詳細には実際の平均評価・件数と、新着順のレビュー一覧を6件ずつ表示します。投稿者・投稿日・星評価・タイトル・本文を表示し、長い本文は「もっと見る」で展開できます。タイトルから個別レビュー詳細へ移動できます。レビューがない場合、読み込み中、取得失敗、範囲外のページにも案内を表示します。お題一覧カードの集計は引き続き準備中です。

お題一覧のカードでは、お題名の下に登録済みタグを詳細画面と同じ`#タグ名`の形式で表示します。タグがない場合は表示を省略し、画面幅に収まらない場合は折り返します。

お題IDはDBが自動採番する正の整数で、詳細画面のURLは`/topics/1`の形式です。登録APIと一覧・詳細APIもIDをJSONの数値で返します。既存のお題は登録日時順で連番へ移行し、お題名・画像・タグ・削除状態を保持します。旧UUID形式のURLは利用できません。登録失敗や削除によって番号に欠番が生じる場合があります。

## レビューの保存基盤

レビューの保存基盤は`Reviews`テーブルです。お題ID・投稿者ID・星評価（整数1〜5）・タイトル（必須、最大50文字）・本文（必須、最大3,000文字）・投稿日時・更新日時を保存します。同じお題と投稿者の組み合わせは1件に制限し、削除後は再投稿できます。投稿日時はDBで初期設定し、更新日時は新規投稿時には空、編集処理で設定する方針です。

お題と投稿者の物理削除は参照制約で拒否し、レビューの連鎖削除を防ぎます。削除済みのお題に属するレビューは通常の取得・集計から除外し、退会した投稿者のレビューは保持します。公開詳細では退会済みの投稿者名を「退会済みユーザー」と表示します。退会時の個人情報削除、編集・削除API、「参考になった」票は未実装です。

## お題別レビュー一覧API

`GET /api/topics/{topicId}/reviews?page=1`はログイン不要で、投稿日時の降順（同時刻はIDの降順）に6件ずつ返します。応答は`items`・`page`・`pageSize`・`totalCount`です。各レビューは`id`・`authorName`・`rating`・`title`・`body`・`createdAt`を含み、投稿者ID・メールは公開しません。退会者の表示名は「退会済みユーザー」です。お題がない・削除済みなら404、ページ番号の不正は400、件数を超えたページは空の一覧を返します。

`GET /api/topics/{id}`の`averageRating`と`reviewCount`も保存済みレビューから算出します。未投稿は`null`・0件です。人気順と「参考になった」票は未実装のため、新着順のみを表示します。DB構造変更・追加Migrationはありません。

## レビュー投稿API

`POST /api/topics/{topicId}/reviews`はログイン済みの一般ユーザー・管理者が利用できます。JSONで`rating`（必須・整数1〜5）、`title`（必須・最大50文字）、`body`（必須・最大3,000文字）を送信します。タイトル・本文は前後の空白を除去してから文字数を検証し、本文内の改行は保持します。空白だけの入力は拒否します。

成功時は`201`と`id`・`topicId`・`authorId`・`rating`・`title`・`body`・`createdAt`・`updatedAt`を返します。投稿者はログイン情報から取得し、ID・投稿日時はDBで設定します。送信JSONで投稿者・ID・日時を指定しても反映しません。初回の`updatedAt`は`null`です。取得先は`GET /api/reviews/{id}`です。投稿APIの応答には`Location`ヘッダーを追加していません。

入力不備やCSRF不備は`400`、未ログイン・退会済み・メール未確認は`401`、存在しないお題・削除済みお題は`404`、同じユーザーの投稿済みお題は`409`を返します。入力・重複エラーは`errors`を持つValidationProblemDetails形式です。先に`GET /api/auth/csrf`でトークンを取得し、`X-CSRF-TOKEN`ヘッダーに指定してください。ログイン後は、そのユーザー用のトークンを取り直します。

お題の公開状態確認から保存までをトランザクションでまとめ、お題行の共有ロックで削除・非公開化との競合を防ぎます。同時投稿はDBの一意制約でも検出し、重複を`409`へ変換します。投稿済みのレビューは上書きしません。DB構造変更・追加Migrationはありません。画面はこのAPIに接続済みです。

## レビュー投稿・詳細画面

お題詳細の投稿ボタンから`/topics/{id}/reviews/new`を開きます。星評価（1〜5、初期未選択）、タイトル（50文字以内）、本文（3,000文字以内）を入力します。前後の空白を除いた文字数を表示し、必須・上限を検証します。投稿中は二重送信・画面遷移・ログアウトを防ぎ、入力中のキャンセル・リンク遷移・ログアウト・再読み込みには確認を挟みます。再ログインして画面を離れる場合も確認し、下書きは保持しません。

成功後は`/reviews/{id}`へ移動し、保存済みの評価・タイトル・本文・投稿者名・投稿日・お題情報を再取得します。詳細URLは未ログインでも閲覧可能で、再読み込みにも対応します。`GET /api/reviews/{id}`は公開情報のみを返し、メールや投稿者IDを含めません。存在しないレビューと削除済みのお題に属するレビューは404です。

`GET /api/topics/{id}/reviews/mine`はCookieの本人が投稿したレビューIDを返します（未投稿・非公開は404、未認証・退会済み・未確認は401）。投稿画面では投稿済みなら新規フォームの代わりに既存レビューを案内します。編集API・画面ができるまでは、Notionの「レビューを編集する」への切り替えは行いません。個別レビュー詳細画面の集計・投稿／編集ボタン・リアクション・他レビューの表示も未対応です。

APIにDB構造変更はありません。APIを起動し直し、Vite画面を再読み込みして確認してください。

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
