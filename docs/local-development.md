# ローカルのDB・画像保存基盤

GA4はローカルでは無効です。本番の計測設定と公開後の確認は[アクセス解析](analytics.md)を参照してください。

## ローカルでの起動

.NET 10 SDK、Node.js 24、npm、Docker Desktop（Linuxコンテナ）を用意します。Docker Desktopを起動し、リポジトリのルートでPowerShellから実行してください。

### 初回セットアップ

```powershell
dotnet restore ReviewOgiri.slnx
npm --prefix ./frontend ci
./scripts/Initialize-LocalSecrets.ps1
docker compose up -d --wait
dotnet run --project ./backend/ReviewOgiri.Api --launch-profile http -- --check-infrastructure
```

初期化スクリプトがDocker用の設定を `.env` に、API用の接続情報をUser Secretsに登録します。接続確認が済んだら、以下のDB手順に従って開発DB・テスト専用DBにMigrationを適用してください。お題を登録するには、本ページの「初期管理者の作成」も実施します。

### 日常の起動・停止

```powershell
docker compose up -d --wait
dotnet run --project ./backend/ReviewOgiri.Api --launch-profile http
```

別のターミナルをリポジトリのルートで開き、画面を起動します。

```powershell
npm --prefix ./frontend run dev
```

[ローカルのトップページ](http://localhost:5174/)を開きます。終了時は各ターミナルで `Ctrl+C` を押し、`docker compose stop` でDBと画像ストレージを停止します。

### ビルド・テスト

テスト専用DBとBlobコンテナを準備してから実行します。バックエンドの配信テストはフロントエンドのビルド成果物を使用します。

```powershell
npm --prefix ./frontend run build
npm --prefix ./frontend run lint
npm --prefix ./frontend test
dotnet test ReviewOgiri.slnx -c Release
```

## OGPとReactの同梱配信を確認する

通常の画面開発は従来どおりViteの5174番を使います。SNSが読む初回HTMLはASP.NET Coreで生成するため、OGPを確認するときはリポジトリ直下で次を実行します。

```powershell
npm --prefix ./frontend run build
dotnet run --project ./backend/ReviewOgiri.Api --launch-profile http
```

既にAPIが起動している場合は停止して再起動します。`http://localhost:5275/topics`などを直接開き、ページのソースに`og:*`・`twitter:*`があることを確認します。お題・レビュー・プロフィールではDB、さらにお題画像を使うページではAzuriteも必要です。Viteの5174番でも画面遷移後のメタ情報は更新しますが、初回HTMLへの埋め込みは行いません。

Developmentの公開オリジンは既定で`http://localhost:5275`です。HTTPSの検証用ドメインなどを使用する場合は、API起動前にそのターミナルの環境変数`Site__PublicOrigin`へ設定します。

Linux App Service向けの本番用ZIPは、Windows PowerShell 5.1以降と標準の`tar.exe`を使い、リポジトリ直下で次を実行して作成します。初回はセットアップ手順の`npm --prefix ./frontend ci`を済ませておきます。

```powershell
./scripts/New-AppServicePackage.ps1
```

スクリプトはReactを毎回再ビルドし、`dotnet publish --configuration Release --runtime linux-x64 --self-contained false`で`artifacts/publish/linux-x64`へ発行します。.NETランタイムは同梱せず、App Serviceの.NET 10を使用します。再実行時はこの専用の発行フォルダーだけを作り直します。発行・ZIP作成・検査のいずれかが失敗した場合はエラー終了し、以前の完成ZIPは保持します。成功時だけ`artifacts/review-ogiri-linux-x64.zip`を置き換え、パス・ファイル数・容量・SHA-256を表示します。失敗時は以前のZIPを今回の成果物として配置しないでください。

ご依頼手帳では`Compress-Archive`が作ったZIP内のWindows形式のパスでLinux App Serviceの配置が失敗したため、こちらも`tar.exe`で作成します。発行フォルダー自体を含めず、APIのDLL・deps/runtimeconfig・設定をZIP直下へ、ReactのHTML・JS・CSSとOGP・ロゴ画像を`wwwroot`へ収録します。ZIP内のパス区切り、絶対パス・親ディレクトリ参照、必須ファイルと空ファイル、ローカル設定・資格情報ファイルの混入を検査します。成果物はGit対象外です。本番の接続文字列やAPIキーをファイルへ書き込まず、App Serviceの環境変数で設定してください。

このスクリプトはDBへの接続・Migration適用・Azureへのアップロードを行いません。App Serviceのスタートアップコマンドは`dotnet ReviewOgiri.Api.dll`とします。ZIPの作成・内容検査と、実際のLinux上での起動・画面・メール・画像の動作確認は別に実施します。発行オプションは[.NET CLIの公式説明](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-publish)、ZIP直下の構成は[App Serviceの公式説明](https://learn.microsoft.com/en-us/azure/app-service/deploy-zip)も参照してください。

本番のアプリ設定では、既存のDB・Blob・メール設定に加えて`Site__PublicOrigin`を設定します。値は`https://sankouninatta.com`のようなHTTPSオリジンのみとし、パス・クエリ・フラグメント・認証情報を含めません。メール内リンク用の`Resend__SiteUrl`とも揃えます。本番で未設定・不正な場合はメタ情報を生成せずエラーにし、受信したHostヘッダーで補完しません。

OGP関連のバックエンドテストもビルド済みのReact成果物を使用します。`npm --prefix ./frontend run build`後に`dotnet test ReviewOgiri.slnx -c Release --filter 'FullyQualifiedName~PageMetadataTests|FullyQualifiedName~ImageDimensionsTests'`で、初回HTML・本番モードの配信・公開範囲・画像寸法を確認できます。方針と公開後の確認事項は[OGP方針](ogp.md)を参照してください。

## DB・画像保存基盤の起動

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

接続確認コマンドは両DBへの接続と非公開Blobコンテナの作成・プロパティ取得を行い、APIを起動せず終了します。通常の`/health`はAPIの起動確認のみです。

Identityとお題・タグのMigrationは、このローカル開発DBとテストDBに2026年9月24日までに適用済みです。別の開発環境でも起動時には自動適用しません。明示的に適用する場合は、接続先が`review_ogiri`であることを確認してから以下を実行します。EF Core CLIが未導入なら、先に`dotnet tool install --global dotnet-ef --version 10.0.10`で用意します。

```powershell
dotnet ef database update --project ./backend/ReviewOgiri.Api --startup-project ./backend/ReviewOgiri.Api
```

IdentityのMigrationは管理者ロールの種類だけを登録します。お題・タグのMigrationは空のテーブルを作成し、初期データは投入しません。管理者アカウントや初期パスワードも自動作成しません。ユーザー登録・ログインとローカルでのメール確認を実装済みです。Resendを設定すると確認メールを送信できます。

### お題IDの連番化

`20261005070648_UseSequentialTopicIds`は2026年10月5日にローカル開発DBとテストDBへ適用済みです。既存のお題を登録日時順で1から採番し、`TopicTags.TopicId`も同じ番号へ更新します。お題の内容、Blobの保存名、タグ、登録日時、削除状態は保持します。新規登録ではDBのIdentity列が続きの番号を発行します。

別の環境でこのMigrationを適用する際は、APIを停止して接続先を確認し、先にDBバックアップを取得してください。ローカル開発DBの例です。バックアップには認証情報も含まれるため、Gitには登録せず管理してください。

```powershell
docker compose exec -T postgres pg_dump -U review_ogiri_user -d review_ogiri -Fc -f /tmp/review-ogiri-before-topic-ids.dump
docker compose cp postgres:/tmp/review-ogiri-before-topic-ids.dump "$env:TEMP/review-ogiri-before-topic-ids.dump"
dotnet ef database update --project ./backend/ReviewOgiri.Api --startup-project ./backend/ReviewOgiri.Api
```

元のUUIDは連番から復元できないため、このMigrationの`Down`による巻き戻しは拒否します。元のUUIDへ戻す必要がある場合は、適用前のバックアップを復元してください。旧UUID形式のURLも移行後は利用できません。

## ゲスト投稿のMigration

`20261114135440_AllowGuestReviews`は、`Reviews.AuthorId`のNOT NULL制約だけを解除します。既存の投稿・票・外部キー・会員の重複投稿制約は保持します。2026年11月14日にテスト専用DBと開発DBへ適用済み。開発DBでは投稿者IDがNULL許可となったことと、レビュー11件・票14件・お題49件が適用前後で同数であることを確認しました。本番DBには未適用です。

開発DBでは接続先がこのプロジェクトの`127.0.0.1:5434 / review_ogiri`であることを確認して、既存の`dotnet ef database update --project ./backend/ReviewOgiri.Api --startup-project ./backend/ReviewOgiri.Api`を実行し、APIを再起動します。本番はバックアップ・接続先・差分SQLを確認して別途適用します。起動時の自動適用はしません。

ゲスト行がある状態で旧アプリを起動すると、投稿者の必須参照を前提とする取得処理に問題が生じます。ゲスト投稿の受付後は旧版へ単純に戻さないでください。MigrationのDownは投稿者IDを再び必須にするため、ゲスト行があれば失敗します。巻き戻しのためにゲスト行を削除・別ユーザーへ付け替える処理は用意しません。

ゲスト投稿の連続リクエストは、サーバーが認識する接続元IPごとに1分5回まで（入力・CSRF失敗を含む）です。IPはレビュー行へ保存せず、制限はプロセス内のメモリーで管理します。同じIPの利用者は制限を共有し、再起動や複数インスタンスをまたぐ厳密な制限ではありません。プロキシ配下で本来の接続元IPを取得できない場合は制限が共有されるため、本番公開前にApp Service経由の接続元を確認してください。クライアント送信の転送ヘッダーを無条件で信用する設定は追加していません。

ゲストは同じお題への複数投稿が可能で、編集・削除・アカウントへの引き継ぎはありません。投稿者名は「ゲスト」固定。利用条件・問い合わせ窓口は投稿フォーム・利用規約・プライバシーポリシーを確認してください。投票・取消は従来どおりログインが必要です。

## レビューの保存基盤

`20261006075128_AddReviews`は2026年10月6日にローカル開発DB・テストDBに適用済みです。`Reviews`テーブルと、評価範囲・必須入力・重複・参照先の制約だけを追加します。既存のお題・タグ・ユーザーの内容と関連付けを適用前後で照合し、変更がないことを確認しました。新規レビューの投入は行っていません。

別の環境では、上記のMigration適用手順で接続先を確認してから実行してください。起動時には自動適用しません。レビュー保存のテストは`127.0.0.1:5434 / review_ogiri_test`を検証した後、一時スキーマでMigration・保存・制約を検証し、そのスキーマだけを片付けます。

このMigrationを巻き戻すと`Reviews`テーブルと保存済みレビューが削除されます。通常は巻き戻さず、データがある環境ではバックアップ・影響確認と明示的な許可が必要です。レビュー投稿API・画面、個別レビューの閲覧API・画面は実装済みです。お題詳細のレビュー一覧・平均評価・件数は実装済みです。本人のレビュー編集API・画面も実装済みです。本人のレビュー削除API・画面も実装済みです。参考になった票の保存基盤・投票・取消APIと画面は実装済みで、人気順は未実装です。

## 「参考になった」票のMigration

投票・取消APIと取得レスポンスの追加には、この保存基盤以外の追加Migrationは不要です。APIを再起動して利用してください。投票APIのHTTPテストも検証済みのテスト専用DBへ、テストが作成したお題・レビュー・投票者だけを書き込み、終了時に後片付けします。仕様は[投票・取消API](feature-details.md#参考になったの投票取消api)を参照してください。

`20261011075742_AddReviewHelpfulVotes`は2026年10月11日にローカル開発DB・テストDBへ適用済みです。`ReviewHelpfulVotes`テーブル、レビューIDと投票者IDの一意制約、両方への外部キーを追加します。レビュー削除時は票も削除し、ユーザーの物理削除は票が残っている場合に拒否します。両DBで既存11テーブルのデータを適用前後で照合し、変更がないことを確認しました。票の初期データは投入していません。

別の環境では、このガイドのMigration適用手順で接続先を確認してから実行してください。起動時には自動適用しません。適用後はAPIを再起動してください。保存テストはテスト専用DBの接続先を検証し、一時スキーマだけで実行・後片付けします。巻き戻すと票テーブルと保存済みの票が失われるため、データがある環境ではバックアップ・影響確認と明示的な許可が必要です。

当初のログイン投稿・編集・削除・詳細取得・本人の投稿確認・お題別一覧APIとお題詳細の集計は既存DB構造を使用します。ゲスト投稿の追加には上記のAllowGuestReviews Migrationが必要です。APIを再起動して利用します。仕様は[レビュー投稿API](feature-details.md#レビュー投稿api)を参照してください。投稿APIのHTTPテストはテスト専用DBを検証してから、テストが作成したお題・ユーザーにだけ書き込みます。終了時はそのレビュー・お題・ユーザーだけを削除します。

## レビューの非公開管理

`20261110122911_AddReviewModeration` を、[既存のMigration適用手順](#ローカルのdb画像保存基盤)で接続先を確認してから適用し、APIを再起動します。既存のレビューは公開状態を維持します。

管理者で公開レビューの詳細を開き、「レビューを非公開にする」から理由を入力します。「管理画面」から「非公開レビューを管理する」へ進み、対象の本文と理由を確認して「公開に戻す」を選ぶと、同じURLで公開に戻ります。お題が非公開または削除済みの場合は再公開できません。非公開中は公開画面・集計から除外し、本文・票・投稿済みの枠を保持します。操作した管理者・日時・非公開理由を履歴に記録します。

## 未確認アカウントの手動整理

`20261110152832_AddUserRegisteredAt` を適用し、APIを再起動します。新規の一般登録には登録日時が保存されます。既存アカウントの登録日時は未設定のままです。

「管理画面 → 未確認アカウントの整理」で対象件数を確認し、削除ボタンの確認ダイアログで確定します。登録から7日以上経過したメール未確認の一般アカウントが対象です。確定時にも対象条件を確認し、実際の削除件数を表示します。削除されるまでは従来どおりメール確認・再送ができ、削除されたメールアドレスは再登録できます。

## 一般ユーザーの登録・ローカル確認

Docker・API・フロントエンドを通常の手順で起動し、`http://localhost:5174/register`を開きます。フォームを送信すると未確認の一般ユーザーとして保存され、確認案内画面に進みます。「ローカル開発用の確認リンクを開く」から確認を完了し、`/login`でログインしてください。管理者権限は付与されません。

ローカル確認リンクは、APIキー未設定のDevelopment環境でlocalhost向けのリクエストに限定した代替手段です。本番の本人確認には使えません。確認リンクは24時間有効で、再発行は60秒以上あけます。再発行すると以前のリンクは無効になります。確認リンクをログやGitへ保存しないでください。案内画面を再読み込みしてリンクが消えた場合は、メールアドレスを入力して再発行してください。

利用規約は`http://localhost:5174/terms`で未ログインでも全文を閲覧できます。第10条と末尾に問い合わせ用メールアドレスを掲載しています。プライバシーポリシーの案は `http://localhost:5174/privacy` で確認できます。公開前に運用と記載内容を照合します。新規登録機能の追加にDB構造の変更はなく、追加Migrationの適用は不要です。

### 確認メールを実際に送る

Resendで認証済みの送信ドメインに限定した送信専用キーを用意します。リポジトリ直下のPowerShell 7で次を実行し、プロンプトにキーを入力します。入力は伏字になり、キーをコマンド履歴に残さずUser Secretsに保存できます。

```powershell
@{ 'Resend:ApiKey' = (Read-Host 'Resend APIキー' -MaskInput) } |
  ConvertTo-Json | dotnet user-secrets set --project ./backend/ReviewOgiri.Api
dotnet user-secrets set 'Resend:From' '参考になった？ <no-reply@notify.sankouninatta.com>' --project ./backend/ReviewOgiri.Api
dotnet user-secrets set 'Resend:SiteUrl' 'http://localhost:5174' --project ./backend/ReviewOgiri.Api
```

APIを再起動し、同じPCで自分が受信できる未登録のメールアドレスを使って新規登録します。受信したメールのリンクから確認し、ログインまで試してください。再送は60秒以上あけて試せます。キーを削除してAPIを再起動するとローカル確認リンクに戻ります。

本番では、サーバーのアプリ設定で `Resend__ApiKey`、`Resend__From`、`Resend__SiteUrl` を設定します。サイトURLには確認画面を配信するHTTPSの公開オリジン（例 `https://sankouninatta.com`）を指定します。

### パスワード再設定を確認する

同じResend設定で、ログイン画面の「パスワードをお忘れですか？」から、受信できる確認済みメールアドレスを入力します。届いたリンクを30分以内に開き、新しいパスワードでログインできることを確認します。再送を試す場合は60秒以上あけてください。再設定リンクは登録先メールで受け取ります。Resend未設定時は申請APIが`503`を返します。

## お題の公開状態のMigration

お題の論理削除機能は既存の`DeletedAt`列を使用するため、追加Migrationは不要です。APIを再起動して利用してください。画像・レビューなどは保持します。削除テストでは接続先がテスト専用DBであることを検証し、テストで作成したお題・投稿者・レビュー・タグだけを後片付けします。開発DBのお題を表示確認のために削除することはありません。

`20261007113658_AddTopicPublication`は2026年10月7日にローカル開発DB・テストDBへ適用済みです。`Topics.IsPublished`を既定値falseで追加し、既存の削除されていないお題をtrueへ移行します。既存のお題・タグ関連・レビュー・ユーザーの内容を適用前後で照合し、変更がないことを確認しました。開発DBの適用前バックアップは、Git対象外の`.tmp/review-ogiri-before-publication.dump`に保存しています。

別の環境では、このガイドのMigration適用手順で接続先を確認してから実行してください。起動時には自動適用しません。適用後はAPIを再起動してください。巻き戻すと公開状態の列が失われるため、通常は巻き戻さず、データのある環境ではバックアップと影響確認が必要です。詳細は[お題の公開・非公開仕様](topic-publication.md)を参照してください。

## 初期管理者の作成

Migrationを適用した開発DBに、運営者が所有するメールアドレスを確認してから管理者を作成します。APIを起動していない対話型PowerShellで、リポジトリ直下から実行します。

```powershell
dotnet run --project ./backend/ReviewOgiri.Api --launch-profile http -- --create-initial-admin
```

コマンドは接続先のホスト・ポート・DB名を表示し、DB名の再入力を求めます。必ず`127.0.0.1:5434 / review_ogiri`であることを確認してください。その後、管理者のメールアドレス・表示名・パスワードを入力します。パスワード入力は表示されず、確認用に2回入力します。メールアドレスを管理していることの確認に答えた場合のみ、そのアドレスをメール確認済みとして登録します。

パスワードをコマンド引数、環境変数、設定ファイル、ログには記載しないでください。Identityの`UserManager`がハッシュ化して保存します。既に管理者がいる場合、追加の管理者は作成されません。失敗時は終了コード1を返し、ユーザーとロールを途中まで保存しません。このコマンドはHTTPのAPIを起動しません。

本番環境では開発用の`--launch-profile http`を使わず、配置したAPIのDLLに`--create-initial-admin`を渡します。接続先DBと実行権限を確認した運営者だけが対話型端末から実行してください。DB接続設定は本番環境の安全な設定管理から渡し、コマンドは接続文字列やパスワードを出力しません。作成後は`/login`からログインし、管理画面の`/admin/topics/new`でお題を登録できます。

停止は`docker compose stop`、再開は`docker compose start`です。`docker compose down`では保存データが残ります。`docker compose down -v`は保存データも削除するため、通常は使用しません。既存Volumeのパスワードは`.env`を書き換えるだけでは変更できません。
