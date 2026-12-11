# Nxアーキテクチャ サーバーコントローラー仕様（NxDataController）

## 1. 概要と設計方針

`NxDataController<T, TKey>` は、サーバー側におけるデータCRUD・ロック制御・同期データ配信の共通基盤となる抽象コントローラーです。

* **クライアント側 Sync ラッパーとの対称性**
  * クライアント側の Sync ラッパーと同様に、`BaseDataObj<TKey>` およびサーバー側マネージャー（`IsrvBaseDataObjMgr<T, TKey>`）を用いて処理を実行します
* **エンティティ非依存の共通パイプライン**
  * すべてのエンドポイントはメタデータ属性（`NxObjsMetaDataAttribute`）に基づいて動作するため、どのエンティティでも同一の構造・同一の検証・ロック・トランザクション制御でサーバーCRUDを行います
* **フックによる局所拡張**
  * 具象コントローラー側で基本CRUDロジックを実装する必要はありません。エンティティ固有の業務要件や分岐判定がある場合のみ、用意された `protected virtual` フック・メソッドをオーバーライドします
* **認証・テナント境界の強制と認証基盤の扱い**
  * コントローラー全体に `[Authorize]` が適用されており、リクエストごとに解決したテナント情報（`_tenantCode`）とユーザー情報（`_userID`）を全データ行へ強制適用します
  * 試験利用や標準構成では `NxRebuild` 標準の認証基盤（`UserManager<ApplicationUser>`）をそのまま利用できます。企業システムへ組み込む場合は認証基盤そのものは企業側の仕組みを利用し、抽象クラス（`NxDataController`）の認証解決口（`SetUserInfo()` 等で `_tenantCode` と `_userID` を取得・設定する部分）で `tenant_code` と `user_id` を取り出せるように差し替える前提とします

---

## 2. 共通初期化パイプライン（`CreateObjMgrAsync`）

各エンドポイントでは、実処理に入る前に必ず `CreateObjMgrAsync(RecordQuery query)` を呼び出し、リクエスト単位の実行コンテキストを構築します。

1. **ユーザー・テナント情報の解決（`SetUserInfo`）**：試験時は `NxRebuild` 標準の認証基盤から、企業システム組み込み時は差し替えた認証解決口からログイン中の `user_id` と `tenant_code` を取得し、`_userID` と `_tenantCode` を確定します（コントローラーおよび `CreateMgrInstance` 経由でサーバー側マネージャーからも参照できるようにします）
2. **DB接続の確保（`EnsureConnection`）**：リクエスト専用の `NpgsqlConnection` をオープンし、`HttpContext.Response.RegisterForDispose` でレスポンス終了時の自動破棄（プール返却）を登録します
3. **スキーマ・型マッパー初期化（`InitializeNxApi`）**：`NxSchemaCache` から最新スキーマを取得し、`NxTypeMapper` の参照をセットします
4. **マネージャー生成と初期化**：具象クラスが実装する `CreateMgrInstance(uid)` で `IsrvBaseDataObjMgr<T, TKey>` を生成し、`InitializeAsync(query)` で対象データをロードします

---

## 3. SyncラッパーメソッドとAPIエンドポイントの対応

クライアント側の Sync ラッパーと `NxDataController` のエンドポイントは機能単位で対応しています。

| Syncラッパー側（クライアント） | APIエンドポイント（サーバー） | 主な役割 |
| :--- | :--- | :--- |
| `LoadCatalog` 等 | `GET catalog` | 一覧・ツリー表示用の軽量カタログデータの取得 |
| `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync` | `GET sync/{refreshedAt}` | 差分同期・条件検索・ページング・ID指定による正本JSON同期 |
| `DataOpenAsync` | `POST DataOpenLatest` | 編集開始時のロック取得と最新正本JSONの取得 |
| `SaveAsync` | `POST Save/{dataId}` | 検証、ロック確認・競合判定・データ分岐保存（`AllowBranchOnSave` 準拠）、ロック延命、結果返却 |
| `ReNameAsync` | `POST ReName/{dataId}/{newName}` | 名称変更の検証・ロック確認・DB更新・ロック解除・結果返却 |
| `DeleteDataAsync` | `POST Delete` | 複数IDに対する個別検証・ロック・トランザクション削除 |
| `SetLockAsync` / `SetUnLockAsync` / `DataCloseAsync` | `POST SetLockStatus` | 明示的なロック取得およびロック解除 |

---

## 4. エンドポイント仕様詳細

### 4.1 カタログ取得：`GET catalog`

クライアントが同期完了前にデータ一覧や階層構造を構築できるよう、最小限のメタ列のみを軽量に返却します。

* **クエリ構築**：`RecordQuery` およびカンマ区切りの `ids`（指定時）を `q.TargetIds` に変換して `CreateObjMgrAsync(q)` を実行します
* **返却カラム**：主キー列（`_priTblPkColList`）、親ID（`_parentIdCol`）、データ名（`_nameColName`）、データタイプ（`_dataTypeCol`）、ロック日時（`_lockedAtCol`）、更新日時（`_updatedAtCol`）
* **拡張ポイント**：`AddCatalogColumns(obj, row)` をオーバーライドすることで、エンティティ固有の列をカタログ行へ追加できます

### 4.2 同期・差分取得：`GET sync/{refreshedAt}`

差分同期・条件付き同期・ページング同期・対象ID指定同期を一括で担います。

* **差分条件の自動付与**：`And` / `Or` / `TargetIds` / `Keyword` のカスタム条件が空であり、かつ `refreshedAt > DateTime.MinValue` の場合、`_updatedAtCol >= refreshedAt` または `_lockedAtCol >= refreshedAt` を `Or` 条件として自動追加します
* **JSONシリアライズ**：条件に一致した各オブジェクトを `obj.TblToJson()` でシリアライズし、`SyncItem<TKey>`（`DataId` と `Data`）のリストへ格納します
* **返却値（`NxOperationResult<TKey>`）**
  * `SyncItems`：同期対象データ群
  * `RefreshedAt`：`DateTime.UtcNow.AddSeconds(-10)`（通信遅延・時刻ズレ吸収用のマージン付き基準時刻）
  * `PageIndex` / `TotalCount` / `TotalPageCnt`：ページング情報

### 4.3 編集開始・ロック取得：`POST DataOpenLatest`

クライアントの `DataOpenAsync` に対応し、編集中ロックの確保と最新データの取得を行います。

1. 対象 `dataId` でマネージャーを初期化し、`DataObj._SetLockAsync()` を実行します
2. **レコード未存在（`!lockst.Exists`）**：新規データ扱いとして `LockStatus` を返却します（`RawData = null`）
3. **編集不可（`!lockst.CanEdit || lockst.Result != LockResult.Success`）**：他ユーザーによるロック中などの業務エラーとして、`Ok` ステータスで `ValidationErrorCode = LockedByOther` と `LockStatus` を返却します（JSON本体は返しません）
4. **編集可能**：`dataObj.TblToJson(dataId, null)` で正本JSONを取得し、`SyncItems`（1件）と `LockStatus` を返却します

### 4.4 保存：`POST Save/{dataId}`

クライアントの `SaveAsync` に対応し、検証からロック確認・競合時のデータ分岐保存・DB書き込み・ロック延命までを一貫処理します。

* **分岐可否プロパティ（`AllowBranchOnSave`）**：クエリパラメータではなくコントローラーのプロパティ（`protected virtual bool AllowBranchOnSave => true;`）で制御します
  * `AllowBranchOnSave == true`（既定）：既存データの保存で競合を検出した場合、既存データを上書きせず別データ（別世界線）として新規保存します
  * `AllowBranchOnSave == false`：競合を検出した場合、保存を行わず `BadRequest`（`ValidationErrorCode = LockedByOther`）を返却します

#### 処理フロー

1. **受信JSONの事前パースと構造検証**
   * ロック取得やトランザクション開始の前に `ReceiveJson` を `List<TableJson>` へデシリアライズし、親テーブル（`_primaryTableName`）の行が存在することを検証します。不正な場合は即座に `BadRequest` を返却します
2. **既存または新規オブジェクトの取得とバリデーション**
   * `CreateObjMgrAsync` で対象 `dataId` を検索し、存在すれば既存オブジェクト（`isNew = false`）、存在しなければ `_dataObjMgr.CreateNewDataObj(default)` で新規オブジェクト（`isNew = true`）を用意します
   * `obj._Validate(OperationType.Save, ReceiveJson)` を実行し、失敗時は `BadRequest` を返却します
3. **JSON内IDの読み取りと整合性確認**
   * 親テーブル行の主キー列（`obj.IdColName`）から `rowId` を読み取ります
   * `TKey` が `Guid` の場合、クライアント発行のIDを使用するため `rowId` が読み取れなければエラーとします
   * 既存データ保存（`!isNew`）では、ロック対象（`obj.DataID`）とJSON内のID（`rowId`）が一致しない保存を不正として拒否します
4. **ロック取得とデータブランチ（分岐保存）判定**
   * `obj._SetLockAsync()` を実行します
   * 新規データ（`isNew == true`）では競合しないため分岐判定を行いません
   * 既存データ（`!isNew`）では、まず `lockst.HasError` を確認し、ロック処理自体のエラーであれば分岐せず `BadRequest` を返却します
   * 続いて `ShouldBranchOnSave(obj, lockst, workingRaw)`（既定：`!lockst.Exists || !lockst.CanSave`）を呼び出し、結果を `SaveBranched` に設定します
   * `SaveBranched == true` かつ `!AllowBranchOnSave` の場合は、書き込みを行わず `BadRequest`（`ValidationErrorCode = LockedByOther`）を返却します
5. **分岐保存（`SaveBranched == true`）時のオブジェクト切り替えとID採番ルール**
   * **新規オブジェクトへの切り替え**：元データの状態（`_rawData` や既存ロック情報など）を引きずらないよう、既存 `obj` は破棄して `_dataObjMgr.CreateNewDataObj(default)` で新規オブジェクトへ切り替えます。以降の処理は新規保存と同じ経路を通ります
   * **`Guid` キーの扱い**：
     * 非分岐の新規保存（`typeof(TKey) == typeof(Guid) && !SaveBranched`）では、クライアントで生成された `rowId` をそのまま `obj.DataID` に設定します
     * 分岐保存（`SaveBranched == true`）では元データと同じIDを使用できないため、`rowId` は設定せず次の採番ステップで必ず新しいIDに差し替えます
   * **ID採番と親子テーブルへの反映（`SaveBranched || obj.DataID == default`）**：
     * `EnsureIDForSave(obj, tran)` で新しい `realID` を採番し、`obj.DataID` および親テーブル行の `primaryRow[obj.IdColName]` を `realID` に書き換えます
     * **明細テーブルのID（FK）の扱い**：コントローラー側では明細行のJSONを直接書き換えません。後続の `JsonToTblAsync` が明細行を書き込む際、明細テーブルのPK列のうちテナント列および親ID列を `obj` の値（＝採番された `realID`）で自動上書きするため、受信JSONの明細行に元のIDが含まれていても新IDのデータとして保存されます（明細PKにテナント列・親ID列が含まれる前提）
6. **テナントコードの強制**
   * 受信した全テーブル・全行の `_tenantCodeCol` に、認証情報から解決した `_tenantCode` を上書きします
7. **トランザクション内の書き込み順序**
   1. `BeforeSaveProcess(obj, workingRaw, tran)`（保存前フック。失敗時はロールバックして `BadRequest` を返却）
   2. 親テーブル行の `_updatedAtCol` に `DateTime.UtcNow` を設定し、`obj.JsonToTblAsync(saveJson, tran)` でDBへ反映（既存明細の削除は `JsonToTblAsync` の先頭で自動実行されます）
   3. `obj._ReWriteLockInfoAsync(tran, null, null)`（ロック情報のDB再書込・延命。新規行および分岐保存された新行にはここで初めてロックが付与されます。失敗・他人ロック検知時は `BadRequest` を返却）
   4. `AfterSaveProcess(obj, workingRaw, tran)`（保存後フック。失敗時はロールバックして `BadRequest` を返却）
8. **コミットと結果返却**
   * `tran.Commit()` を実行します
   * `obj` の最新値は同一トランザクション内の `JsonToTblAsync` および `_ReWriteLockInfoAsync` でメモリへ反映済みのため、コミット後のDB再取得は行わず、`RawData`（`obj._rawData`）、`NewID`（`obj.DataID`）、`UpdateAt`、`DataBranched`（`SaveBranched`）を含む `NxOperationResult<TKey>` を返却します

### 4.5 名称変更：`POST ReName/{dataId}/{newName}`

単一データの名称変更を行い、完了後にロックを解放します。

1. `dataObj._Validate(OperationType.Rename, newName)` でバリデーションを実行します
2. `dataObj._SetLockAsync()` でロックを取得し、`HasError`・`!IsTimeValid`・`!IsMine` を検証します
3. `dataObj.ReNameAsync(newName)` でDB上の名称を更新します
4. 成否にかかわらず `await dataObj._SetUnLockAsync()` でロックを解除します
5. 成功時は `await dataObj._UpdatePropertiesFromTblAsync()` を実行し、`RawData` と `UpdateAt` を含む `NxOperationResult<TKey>` を返却します

### 4.6 削除：`POST Delete`

`List<TKey> dataLst` とクエリパラメータ `softDelete`（既定値 `false`）を受け取り、ID単位で独立して削除を実行します。

* **個別処理と部分成功許容**：各 `dataId` について「対象存在確認 → `_Validate(OperationType.Delete)` → `_SetLockAsync()` による編集権確認 → トランザクション内削除」を実行します
* **トランザクション内の実行順序（`DeleteInTranAsync`）**
  1. `BeforeDeleteProcess(dataObj, tran)`
  2. `_dataObjMgr.DeleteDataAsync(new List<TKey> { dataObj.DataID }, softDelete, tran)`
  3. `AfterDeleteProcess(dataId, tran)`
* **失敗時のロールバックとロック解除**：個別データの検証失敗・ロック不可・削除失敗・例外発生時は、そのIDを `FailedIds` に記録し（ロック取得済みの場合は `_SetUnLockAsync()` を試行）、残りのIDの処理を継続します。全件失敗時のみ `firstFailure` のエラーコードを `NxOperationResult<TKey>` に設定して返却します

### 4.7 ロック状態操作：`POST SetLockStatus`

`LockCommand<TKey>`（`DataId`, `doLock`）を受け取り、明示的なロック制御を行います。

* `doLock == true` の場合は `dataObj._SetLockAsync()`、`false` の場合は `dataObj._SetUnLockAsync()` を実行します
* 取得した `LockStatus` を `NxOperationResult<TKey>` に包んで返却します（`lockStatus.HasError` が `true` の場合は `OperationErrorCode = ServerException` を付与）

---

## 5. 継承先コントローラーの拡張フック・プロパティ一覧

具象コントローラー側で業務ロジックや独自の分岐判定・ID採番・表示列が必要な場合は、以下の `virtual` / `abstract` メソッドをオーバーライドします。また、保存フック内からは `SaveBranched` プロパティを参照できます。

| メンバー名 | 呼び出しタイミング / 用途 | 主な役割 |
| :--- | :--- | :--- |
| `CreateMgrInstance(Guid userId)` | `CreateObjMgrAsync` 内（必須実装） | エンティティ固有のサーバー側マネージャーインスタンスの生成（必要に応じて `_tenantCode` も渡す） |
| `AddCatalogColumns(obj, row)` | `Catalog` の行生成時 | カタログ一覧に追加の独自カラム値を含める |
| `AllowBranchOnSave`（`protected virtual bool`） | `SaveAsync` の既存データ保存時（`ShouldBranchOnSave` 後） | エンティティ単位で競合時の分岐保存を許可するかを固定（既定 `true`；競合を拒否したい場合は `false` にオーバーライド） |
| `ShouldBranchOnSave(existing, lockst, workingRaw)` | `SaveAsync` の既存データ保存時（ロック取得直後） | 競合時に別データとして分岐保存するかを判定（既定は `!lockst.Exists \|\| !lockst.CanSave`） |
| `SaveBranched`（`protected bool`） | `SaveAsync` 内の保存前後フックから参照可能 | 当該保存リクエストで分岐保存が発生したかどうかを示すフラグ |
| `EnsureIDForSave(obj, tran)` | `SaveAsync` の新規保存・分岐保存時 | 連番採番テーブル等を用いた独自ID採番ロジックの実装 |
| `BeforeSaveProcess(obj, workingRaw, tran)` | `SaveAsync` の `JsonToTblAsync` 書き込み直前 | 保存前の業務整合性チェックや `workingRaw` の加工（失敗時はロールバック） |
| `AfterSaveProcess(obj, workingRaw, tran)` | `SaveAsync` のロック延命直後・コミット前 | 関連テーブル更新、履歴記録、集計更新などの同一トランザクション処理（`SaveBranched` による分岐時の出し分けも可能） |
| `BeforeDeleteProcess(obj, tran)` | `DeleteInTranAsync` の削除実行直前 | 削除可否の追加チェックや関連データの事前処理（失敗時はロールバック） |
| `AfterDeleteProcess(DataID, tran)` | `DeleteInTranAsync` の削除実行直後・コミット前 | 削除後の関連データ整理やログ記録などの同一トランザクション処理 |

---

## 6. 必要モジュールと前提要素（サーバーコントローラー側）

`NxDataController<T, TKey>` を用いてサーバー側CRUD・同期配信・排他制御を構成する場合の必要モジュールと前提要素は以下の通りです。

* **コントローラー・スキーマキャッシュ・DBスキーマ取得基盤**
  * `NxDataController.cs` (`NxDataController<T, TKey>`): カタログ、同期、ロック、保存、名称変更、削除の各エンドポイントと共通パイプライン
  * `NxSchemaCache.cs` (`NxSchemaCache`): プロセス内での `NxTypeMap` キャッシュ管理（`GetAsync` / `Invalidate`）
  * `DBSchemaProvider.cs` (`IDatabaseSchemaProvider`, `DatabaseSchemaProvider`): PostgreSQL の `information_schema` からテーブル・カラム・PK・FK情報を取得し、`ConvertedTableSchema` へ変換
* **認証基盤と `tenant_code` / `user_id` 解決**
  * 試験利用や標準構成では `NxRebuild` 標準の認証基盤（`UserManager<ApplicationUser>`）をそのまま利用できます。企業システム組み込み時は企業側の認証基盤を利用し、抽象クラス（`NxDataController`）の `SetUserInfo()` 等から `tenant_code`（`Guid`）と `user_id`（`Guid`）を取得できるよう解決処理を調整してください
  * コントローラーおよびサーバー側マネージャーの双方が `_tenantCode` と `_userID` を一貫して参照できる形にしておきます
* **共有基盤・エンティティ・サーバー側マネージャー実装**
  * `NxRebuild.shared` 側の `BaseDataObj<TKey>` 派生クラス（`[NxObjsMetaData]` 付与）、`NxValidator<TKey>`、`NxTypeMapper`、`NxOperationResult<TKey>`、`LockState`（`LockStatus` / `LockCommand` / `LockResult`）、`NxDataType`、`RecordQuery` / `Condition`
  * サーバー側マネージャー（`IsrvBaseDataObjMgr<T, TKey>` 実装クラス）および `Npgsql` / `Dapper` / 接続文字列設定（`DefaultConnection`）

---

## 7. サーバーCRUD構築の一連の流れ（新規エンティティ追加手順）

PostgreSQL 側にテーブル・主キー・外部キー・`tenant_code` 等の管理カラムが構築済みである前提で、新規エンティティのサーバーCRUDを立ち上げる標準手順は以下の通りです。

### 7.1 必要なファイル構成と責務

| レイヤー / 配置先 | ファイル / クラス種別 | 主な責務 |
| :--- | :--- | :--- |
| `NxRebuild.shared`（エンティティ） | `BaseDataObj<TKey>` 派生クラス | エンティティ定義および `[NxObjsMetaData(...)]` 属性の付与 |
| `NxRebuild.shared`（検証・任意） | `NxValidator<TKey>` 派生クラス | エンティティ固有の保存・削除・リネーム制約の実装 |
| 認証基盤（標準または企業実装） | `UserManager<ApplicationUser>` / 認証解決処理 | 認証状態の検証および `tenant_code` / `user_id` の解決・提供 |
| `NxRebuild.Api`（共通基盤） | `DatabaseSchemaProvider` / `NxSchemaCache` | PostgreSQL スキーマ取得、`NxTypeMap` キャッシュ |
| `NxRebuild.Api`（サーバーMgr） | `IsrvBaseDataObjMgr<T, TKey>` 実装クラス | `tenant_code` / `user_id` を踏まえた条件ロード、ID採番、削除処理の実行 |
| `NxRebuild.Api`（コントローラー） | `NxDataController<T, TKey>` 継承クラス | APIルーティング定義、`CreateMgrInstance` 実装、必要フックのオーバーライド |

### 7.2 メタデータの定義（`NxObjsMetaDataAttribute`）

`NxDataController<T, TKey>` と `NxValidator<TKey>` は `NxObjsMetaReader.Read(...)` でメタデータを読み取るため、実際の PostgreSQL スキーマと一致するカラム名・テーブル名を指定します。

* **基本テーブル・識別子**：`PrimaryTable`、`PriTblPKColList`、`IdCol`、`ParentIDCol`、`NameCol`、`DataTypeCol`
* **管理・ロック・同期カラム**：`TenantCodeCol`（`tenant_code`）、`UpdatedAtCol`、`LockedAtCol`、`LockedByCol`
* **明細・集計・ワークテーブル**：`DetailTableList`、`DetailTblPKJson`（テーブル名とPK列配列のJSONマップ）、`InfoTable`、`WorkPriTable`、`WorkDtlTblList`
* **スキーマ更新時の注意**：テーブルやカラムを変更した際は、`NxSchemaCache.Invalidate()` を呼び出すかアプリケーションを再起動して `NxTypeMap` を再構築します

### 7.3 クラス継承と実装パターン

基本CRUDパイプラインは基底クラスに集約されているため、具象コントローラーではルート属性と `CreateMgrInstance`（および `tenant_code` / `user_id` 解決の接続）を基本構成とし、業務要件に応じてフックやバリデータを追加します。

```csharp
[ApiController]
[Route("api/[controller]")]
public class SampleEntityController : NxDataController<SampleEntityObj, Guid> {
    public SampleEntityController(
        IConfiguration config,
        UserManager<ApplicationUser> userManager,
        IDatabaseSchemaProvider schemaProvider)
        : base(config, userManager, schemaProvider) {
    }

    protected override IsrvBaseDataObjMgr<SampleEntityObj, Guid> CreateMgrInstance(Guid userId) {
        // 基底クラスが確保したリクエスト専用接続（_db）、_tenantCode、userId を渡して生成
        return new SampleEntitySrvMgr(_db, _tenantCode, userId);
    }

    // 必要に応じて拡張フックのみをオーバーライド
    // protected override bool AllowBranchOnSave => false;
    // protected override bool ShouldBranchOnSave(BaseDataObj<Guid> existing, LockStatus lockst, List<TableJson> workingRaw) { ... }
    // protected override Task<NxOperationResult<Guid>> BeforeSaveProcess(...) { ... }
}