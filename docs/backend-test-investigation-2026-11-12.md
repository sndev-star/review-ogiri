# バックエンドテスト失敗の検証

検証日：2026年11月12日。既存のOGP関連の未コミット変更を含む作業ツリーで実施。初回は原因調査のみ。その後のテスト管理者削除とレビュー保存テスト修正を下記「追加対応」に記載。アプリコードとMigrationは変更していない。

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

## 本番公開への判断

当初の列不在7件と既存管理者による1件は対応済み。対象7件の単独実行では検証本体まで成功したが、全体実行時のDB読み取りエラー1件が残っているため、公開前のバックエンド検証完了とは扱わない。失敗箇所・例外・実行条件は上記とGit対象外のTRXに記録した。接続問題を調査し、全109件の成功を確認する。

## 再現手順

React成果物を準備し、このプロジェクトのDB・Azuriteを起動してから実行する。詳細は[ローカル開発ガイド](local-development.md)を参照。

```powershell
npm --prefix ./frontend run build
docker compose up -d --wait
dotnet test ReviewOgiri.slnx -c Release
dotnet test ReviewOgiri.slnx -c Release --no-build --no-restore --filter 'FullyQualifiedName~ReviewPersistenceTests|FullyQualifiedName~InitialAdminCreatorTests'
```

今回の実行では既存のReact成果物を使用し、全体テストは`--no-restore`を指定した。結果のTRXと標準出力はGit対象外の`.tmp/backend-test-investigation/`に保存した。失敗ログにはIdentityのユーザー情報が含まれる場合があるため、そのまま外部へ共有しない。
