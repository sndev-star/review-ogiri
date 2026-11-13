# バックエンドテスト失敗の検証

検証日：2026年11月12日、追加調査日：2026年11月13日。初回は既存のOGP関連の未コミット変更を含む作業ツリーで原因調査のみ実施。その後のテスト管理者削除とレビュー保存テスト修正、翌日の接続エラー調査と直列化を下記に記載。最新の結果は、直列化後のRelease全体実行2回とも109件成功・失敗0件・スキップ0件。アプリコードとMigrationは変更していない。

## 結果

- Releaseの全体テストを2回実行：いずれも109件中101件成功、8件失敗、スキップ0件。同じ8件が同じ原因で失敗した。
- 失敗した2クラスだけの実行：8件中8件失敗。同じ原因で再現した。
- PostgreSQL・Azuriteは起動済みでhealthy。テストの接続先検証が`127.0.0.1:5434 / review_ogiri_test`、画像保存テストがローカルAzuriteの`topic-images-test`だけを対象とすることをコードで確認した。
- テストDBの読み取り確認では適用済みMigrationは8件、Adminロールを持つユーザーは1件。メールアドレス・パスワード・接続文字列は記録しない。

## 失敗原因と修正方針

### ReviewPersistenceTests：7件

全件が共通の準備処理`TestStore.CreateAsync`の`SaveChangesAsync`（検証時点の277行目）で失敗した。PostgreSQLのエラーは`42703: column "RegisteredAt" of relation "AspNetUsers" does not exist`。

このテストは一時スキーマを作り、`20261005070648_UseSequentialTopicIds`までMigrationを適用した後、現在の`ApplicationUser`をEF Coreで保存している。現在のモデルには`RegisteredAt`があるが、列の追加は`20261110152832_AddUserRegisteredAt`であり、その時点のテーブルには存在しない。共有テストDBへのMigration適用漏れではなく、過去のDB構造へ現在のモデルで書き込むテスト準備の問題。

修正時は、旧構造へのユーザー投入を当時存在した列だけのSQLに変更する。現在のモデルによる保存・読み取りは最終Migration適用後に限定する。お題の旧データ投入には既にこの方式が使われている。

さらに`seedReview: true`の4件では、`20261007113658_AddTopicPublication`までの構造に現在の`Review`を保存している（検証時点の288〜290行目）。現在のモデルにある`HiddenAt`は後続の`20261110122911_AddReviewModeration`で追加されるため、ここも当時の列だけのSQLに変更する必要がある。これはコードとMigrationの照合で確認した後続の不整合であり、今回の実行は先行する`RegisteredAt`で止まっている。

過去のMigrationの検証を維持するため、最初から最新Migrationを適用して回避したり、適用済みMigrationを編集したりしない。修正後は7件すべてについて保存・制約・票の保持・論理削除の検証本体まで到達することを確認する。

### InitialAdminCreatorTests：1件

`CreateAsync_CreatesHashedAdminOnlyOnce`の冒頭（検証時点の47行目）にある「管理者が0件」の検証で失敗した。単独対象の実行でも再現し、読み取り確認でも共有テストDBに管理者が1件存在していた。

このテストは共有の`public`スキーマを使っており、他のデータが存在しないことを前提にしている。既に`AdminUsers`コレクションで並列実行を止めているため、その設定だけでは永続的に残ったデータを分離できない。既存管理者が作られた経緯は今回特定していない。

再発防止としては初期管理者テスト専用の一時スキーマに最新Migrationを適用し、WebApplicationFactoryのDbContextもそのスキーマとMigration履歴へ接続する方法を推奨する。Identity標準のパスワードハッシュ、メール確認、ロール付与、二人目の拒否を引き続き検証し、終了時には自分で作ったスキーマだけを片付ける。テスト実行時に既存管理者を自動削除したり、管理者がいたらテストをスキップしたりする実装にはしない。

### 追加対応：既存テスト管理者の削除

ユーザーから「他に影響が出なさそうなら削除してよい」と許可を受け、対象を調査した。管理者1件は自動生成形式の`example.test`アドレスで、レビュー・投票・管理操作履歴・IdentityのClaims・Logins・Tokensはすべて0件、ロール所属はAdminの1件だけだった。テストコードにもこのアカウントへの固定依存は見当たらなかった。作成元や残った経緯は引き続き未確定。

接続先が`review_ogiri_test`であることを検証し、トランザクション内で関連テーブルをロックして条件を再確認した後、確認済みIDのユーザー1件だけを削除した。ロール所属1件も外部キーにより削除され、Adminロール自体は保持した。開発DB・Blob・他のユーザーは変更していない。

削除直後の管理者数は0件。`InitialAdminCreatorTests`を再実行し、1件成功・0件失敗を確認した。その後の全体実行は109件中102件成功・7件失敗で、失敗はすべて既知の`ReviewPersistenceTests`の`RegisteredAt`列不在だった。全体実行後も削除対象ユーザーとAdmin所属ユーザーは0件で、今回の削除による新たなテスト失敗はなかった。一時スキーマへの分離は今回実装していないため、今後テストが中断されて管理者が残った場合の再発余地はある。

### 追加対応：レビュー保存テストの初期データ投入を修正

`ReviewPersistenceTests.TestStore.CreateAsync`の旧構造へのユーザー・レビュー投入を、当時存在した列だけを明示するSQLに変更した。ユーザーの必須bool・件数列には従来のEntityと同じ初期値を指定し、レビューのお題IDはSQLパラメーターで渡す。段階的なMigrationと、最新モデルによる保存・制約・データ保持の既存検証は維持した。テストDBの接続先ガードと一時スキーマだけの後片付けも維持している。

修正後の対象7件はすべて成功。続く全体実行は109件中108件成功・1件失敗で、`HelpfulVote_RespectsPublicationAndLogicalDeletion`の最新Migration適用後のレビューID取得（221行目）に`NpgsqlException: Exception while reading from stream`が発生した。内側の例外はI/O中止を示すIOException・SocketException。`RegisteredAt`・`HiddenAt`の列不在は解消したが、過去にも記録されたDB読み取りエラーは別件として再現した。接続リトライやテストのスキップによる回避は追加していない。

同じ条件の全体再実行でも108件成功・1件失敗となり、同じテストの同じ行でDB読み取りエラーが再現した。その後の対象7件だけの再実行はすべて成功し、対象クラスだけなら2回とも7件成功、全体実行では2回とも同じ1件失敗という結果になった。一時的な1回限りの障害として完了扱いせず、全体実行時の接続問題を次の調査対象とする。

### 追加調査：全体実行時のDB読み取りエラー（2026年11月13日）

変更前のRelease全体実行は、1回目が109件成功、2回目が108件成功・1件失敗。同じ`HelpfulVote_RespectsPublicationAndLogicalDeletion`のレビューID取得で、内側がWindowsの`SocketException (995)`となるI/O中断を再現した。テスト開始から約1.2秒で失敗し、一時的に付けたNpgsqlの接続ログでも対象SQLの開始から約5msで接続がBrokenになっていた。SQLのタイムアウトやDB制約違反ではなく、読み取り中の接続エラーだった。PostgreSQLログには、調査対象期間の再起動・強制切断を示す記録は見当たらなかった。

対象を段階的に絞り、以下を確認した。

- `ReviewPersistenceTests`と`TopicIdMigrationTests`の9件は成功。
- レビュー保存とお題閲覧の2クラスでは10件中9件成功・同じ1件失敗。
- `HelpfulVote_RespectsPublicationAndLogicalDeletion`と`TopicBrowsingTests.GetPage_ReturnsReviewAggregatesAndReflectsChanges`の2件だけでも、同じレビューID取得で1件失敗。TRX上で両テストの実行時間が重なっていた。
- `ReviewPersistenceTests`を既存の`Topic database`コレクションへ加えると、上記2件は順番に実行され、両方成功した。

対処はテストクラスへの`[Collection("Topic database")]`追加と理由のコメントだけとした。一時スキーマでMigrationを行うレビュー保存テストと、同じDBに対するHTTPテストの並行実行を防ぐ。接続先ガード、段階的Migration、制約・公開範囲の検証、後片付けは維持し、リトライ・テストのスキップ・アプリコード・Migration・パッケージの変更は行っていない。調査用の接続ログ設定は取り除いた。

並行実行で再現し、直列化で回避できることは確認したが、OS・Npgsql内部でI/Oが中断する根本原因や、本番リクエストへの影響の有無までは特定していない。テスト実行の安定化と、接続障害そのものの根本原因の特定は区別する。

修正後のRelease全体実行は2回とも109件成功・失敗0件・スキップ0件（約40秒・41秒）。フロントエンドのビルドも成功した。今回のTRXとログはGit対象外の`.tmp/backend-test-investigation/20261113-*`に保存した。調査ログにはSQLやテスト用ユーザー情報が含まれるため、そのまま外部へ共有しない。

## 本番公開への判断

当初の列不在7件と既存管理者による1件は対応済み。残っていたDB読み取りエラーは上記の最小構成で再現し、テストの直列化後に全109件の成功を2回確認した。バックエンド全件テストの再確認は完了。ただし、I/O中断の内部原因特定や初期管理者テストの一時スキーマ化は未完了で、本番環境での接続・メール・画面操作などの公開前検証は別途必要。

## 再現手順

React成果物を準備し、このプロジェクトのDB・Azuriteを起動してから実行する。詳細は[ローカル開発ガイド](local-development.md)を参照。

```powershell
npm --prefix ./frontend run build
docker compose up -d --wait
dotnet test ReviewOgiri.slnx -c Release
dotnet test ReviewOgiri.slnx -c Release --no-build --no-restore --filter 'FullyQualifiedName~ReviewPersistenceTests|FullyQualifiedName~InitialAdminCreatorTests'
```

今回の実行では既存のReact成果物を使用し、全体テストは`--no-restore`を指定した。結果のTRXと標準出力はGit対象外の`.tmp/backend-test-investigation/`に保存した。失敗ログにはIdentityのユーザー情報が含まれる場合があるため、そのまま外部へ共有しない。
