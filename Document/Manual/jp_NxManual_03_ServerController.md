```markdown
# Nxアーキテクチャ サーバーコントローラー仕様（NxDataController）

## 1. 概要と設計方針

`NxDataController<T, TKey>` は、サーバー側におけるデータCRUD・ロック制御・同期データ配信の共通基盤となる抽象コントローラーです[cite: 19, 20]。

* **クライアント側 Sync ラッパーとの対称性**
  * クライアント側の Sync ラッパーと同様に、`BaseDataObj<TKey>` およびサーバー側マネージャー（`IsrvBaseDataObjMgr<T, TKey>`）を用いて処理を実行します
* **エンティティ非依存の共通パイプライン**
  * すべてのエンドポイントはメタデータ属性（`NxObjsMetaDataAttribute`）に基づいて動作するため、どのエンティティでも同一の構造・同一の検証・ロック・トランザクション制御でサーバーCRUDを行います
* **フックによる局所拡張**
  * 具象コントローラー側で基本CRUDロジックを実装する必要はありません。エンティティ固有の業務要件がある場合のみ、用意された `protected virtual` フックをオーバーライドします
* **認証・テナント境界の強制と認証基盤の扱い**
  * コントローラー全体に `[Authorize]` が適用されており、リクエストごとに解決したテナント情報（`_tenantCode`）とユーザー情報（`_userID`）を全データ行へ強制適用します
  * 試験利用や標準構成では `NxRebuild` 側の認証基盤をそのまま利用できます。企業システムへ組み込む場合は認証基盤そのものは企業側の仕組みを利用し、抽象クラス（`NxDataController`）の認証解決口（`_tenantCode` と `_userID` を取得・設定する部分）で `tenant_code` と `user_id` を取り出せるように差し替える前提とします[cite: 19, 20]

---

## 2. 共通初期化パイプライン（`CreateObjMgrAsync`）

各エンドポイントでは、実処理に入る前に必ず `CreateObjMgrAsync(RecordQuery query)` を呼び出し、リクエスト単位の実行コンテキストを構築します[cite: 19, 20]。

1. **ユーザー・テナント情報の解決（`SetUserInfo`）**：試験時は `NxRebuild` 標準の認証基盤から、企業システム組み込み時は差し替えた認証解決口からログイン中の `user_id` と `tenant_code` を取得し、`_userID` と `_tenantCode` を確定します（コントローラーおよび `CreateMgrInstance` 経由でサーバー側マネージャーからも参照できるようにします）
2. **DB接続の確保（`EnsureConnection`）**：リクエスト専用の `NpgsqlConnection` をオープンし、`HttpContext.Response.RegisterForDispose` でレスポンス終了時の自動破棄（プール返却）を登録します
3. **スキーマ・型マッパー初期化（`InitializeNxApi`）**：`NxSchemaCache` から最新スキーマを取得し、`NxTypeMapper` の参照をセットします
4. **マネージャー生成と初期化**：具象クラスが実装する `CreateMgrInstance(uid)` で `IsrvBaseDataObjMgr<T, TKey>` を生成し、`InitializeAsync(query)` で対象データをロードします[cite: 19, 20, 21]

---

## 3. SyncラッパーメソッドとAPIエンドポイントの対応

クライアント側の Sync ラッパーと `NxDataController` のエンドポイントは機能単位で対応しています[cite: 19, 20]。

| Syncラッパー側（クライアント） | APIエンドポイント（サーバー） | 主な役割 |
| :--- | :--- | :--- |
| `LoadCatalog` 等 | `GET catalog` | 一覧・ツリー表示用の軽量カタログデータの取得 |
| `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync` | `GET sync/{refreshedAt}` | 差分同期・条件検索・ページング・ID指定による正本JSON同期 |
| `DataOpenAsync` | `POST DataOpenLatest` | 編集開始時のロック取得と最新正本JSONの取得 |
| `SaveAsync` | `POST Save/{dataId}` | 検証、競合判定・分岐採番、DB保存、ロック維持、結果返却 |
| `ReNameAsync` | `POST ReName/{dataId}/{newName}` | 名称変更の検証・ロック確認・DB更新・ロック解除・結果返却 |
| `DeleteDataAsync` | `POST Delete` | 複数IDに対する個別検証・ロック・トランザクション削除 |
| `SetLockAsync` / `SetUnLockAsync` / `DataCloseAsync` | `POST SetLockStatus` | 明示的なロック取得およびロック解除[cite: 19, 20]

---

## 4. エンドポイント仕様詳細

### 4.1 カタログ取得：`GET catalog`
クライアントが同期完了前にデータ一覧や階層構造を構築できるよう、最小限のメタ列のみを軽量に返却します[cite: 19, 20]。

* **クエリ構築**：`RecordQuery` およびカンマ区切りの `ids`（指定時）を `q.TargetIds` に変換して `CreateObjMgrAsync(q)` を実行します
* **返却カラム**：主キー列（`_priTblPkColList`）、親ID（`_parentIdCol`）、データ名（`_nameColName`）、データタイプ（`_dataTypeCol`）、ロック日時（`_lockedAtCol`）、更新日時（`_updateAtCol`）
* **拡張ポイント**：`AddCatalogColumns(obj, row)` をオーバーライドすることで、エンティティ固有の列をカタログ行へ追加できます[cite: 19, 20]

### 4.2 同期・差分取得：`GET sync/{refreshedAt}`
差分同期・条件付き同期・ページング同期・対象ID指定同期を一括で担います[cite: 19, 20]。

* **差分条件の自動付与**：`And` / `Or` / `TargetIds` / `Keyword` のカスタム条件が空であり、かつ `refreshedAt > DateTime.MinValue` の場合、`_updateAtCol >= refreshedAt` または `_lockedAtCol >= refreshedAt` を `Or` 条件として自動追加します
* **JSONシリアライズ**：条件に一致した各オブジェクトを `obj.TblToJson()` でシリアライズし、`SyncItem<TKey>`（`DataId` と `Data`）のリストへ格納します
* **返却値（`NxOperationResult<TKey>`）**
  * `SyncItems`：同期対象データ群
  * `RefreshedAt`：`DateTime.UtcNow.AddSeconds(-10)`（通信遅延・時刻ズレ吸収用のマージン付き基準時刻）
  * `PageIndex` / `TotalCount` / `TotalPageCnt`：ページング情報[cite: 19, 20]

### 4.3 編集開始・ロック取得：`POST DataOpenLatest`
クライアントの `DataOpenAsync` に対応し、編集中ロックの確保と最新データの取得を行います[cite: 19, 20]。

1. 対象 `dataId` でマネージャーを初期化し、`DataObj._SetLockAsync()` を実行します
2. **レコード未存在（`!lockst.Exists`）**：新規データ扱いとして `LockStatus` を返却します（`RawData = null`）
3. **編集不可（`!lockst.CanEdit || lockst.Result != LockResult.Success`）**：他ユーザーによるロック中などの業務エラーとして、`Ok` ステータスで `ValidationErrorCode = LockedByOther` と `LockStatus` を返却します（JSON本体は返しません）
4. **編集可能**：`dataObj.TblToJson(dataId, null)` で正本JSONを取得し、`SyncItems`（1件）と `LockStatus` を返却します[cite: 19, 20]

### 4.4 保存：`POST Save/{dataId}`
クライアントの `SaveAsync` に対応し、検証から競合分岐・DB保存・ロック維持・最新プロパティ返却までを一貫処理します[cite: 19, 20]。

1. **検証**：既存データまたは新規生成オブジェクトに対し、`obj._Validate(OperationType.Save, ReceiveJson)` を実行します。失敗時は `BadRequest` を返却します
2. **ロック確認と競合分岐**
   * `obj._SetLockAsync()` を実行します
   * `!lockst.CanSave`（他ユーザーによる更新・ロック競合）の場合、エラーで破棄せず `conflictDetected = true` として扱います
   * 新規保存または `conflictDetected == true` の場合、`EnsureIDForSave(obj, tran)` で新しいIDを採番し、親テーブル行およびすべての子テーブル行のIDを新IDへ付け替えて別データとして保存します
3. **テナントコードの強制**：受信した全テーブル・全行の `_tenantCodeCol` に、認証情報から解決した `_tenantCode` を上書きします
4. **トランザクション内の書き込み順序**
   1. `obj._DeleteDetailQueryExecAsync(tran)`（既存明細の削除）
   2. `BeforeSaveProcess(obj, workingRaw, tran)`（保存前フック、`Task<NxOperationResult<TKey>>`）
   3. 親行の `_updateAtCol` に `DateTime.UtcNow` を設定し、`obj.JsonToTblAsync(SaveJson, tran)` でDBへ反映
   4. `obj._ReWriteLockInfoAsync(tran, null, null)`（JSON反映で上書きされたロック情報のDB再書込・延命）
   5. `AfterSaveProcess(obj, workingRaw, tran)`（保存後フック、`Task<NxOperationResult<TKey>>`）
5. **コミットと結果返却**：`tran.Commit()` 後、`obj._UpdatePropertiesFromTblAsync()` でDB上の最新状態をメモリへ反映し、`RawData`、`NewID`、`UpdateAt`、`DataBranched` を含む `NxOperationResult<TKey>` を返却します[cite: 19, 20]

### 4.5 名称変更：`POST ReName/{dataId}/{newName}`
単一データの名称変更を行い、完了後にロックを解放します[cite: 19, 20]。

1. `dataObj._Validate(OperationType.Rename, newName)` でバリデーションを実行します
2. `dataObj._SetLockAsync()` でロックを取得し、`HasError`・`!IsTimeValid`・`!IsMine` を検証します
3. `dataObj.ReNameAsync(newName)` でDB上の名称を更新します
4. 成否にかかわらず `await dataObj._SetUnLockAsync()` でロックを解除します
5. 成功時は `await dataObj._UpdatePropertiesFromTblAsync()` を実行し、`RawData` と `UpdateAt` を含む `NxOperationResult<TKey>` を返却します[cite: 19, 20]

### 4.6 削除：`POST Delete`
`List<TKey> dataLst` とクエリパラメータ `softDelete`（既定値 `false`）を受け取り、ID単位で独立して削除を実行します[cite: 19, 20]。

* **個別処理と部分成功許容**：各 `dataId` について「対象存在確認 → `_Validate(OperationType.Delete)` → `_SetLockAsync()` による編集権確認 → トランザクション内削除」を実行します
* **トランザクション内の実行順序（`DeleteInTranAsync`）**
  1. `BeforeDeleteProcess(dataObj, tran)`
  2. `_dataObjMgr.DeleteDataAsync(new List<TKey> { dataObj.DataID }, softDelete, tran)`
  3. `AfterDeleteProcess(dataId, tran)`
* **失敗時のロールバックとロック解除**：個別データの検証失敗・ロック不可・削除失敗・例外発生時は、そのIDを `FailedIds` に記録し（ロック取得済みの場合は `_SetUnLockAsync()` を試行）、残りのIDの処理を継続します。全件失敗時のみ `firstFailure` のエラーコードを `NxOperationResult<TKey>` に設定して返却します[cite: 19, 20]

### 4.7 ロック状態操作：`POST SetLockStatus`
`LockCommand<TKey>`（`DataId`, `doLock`）を受け取り、明示的なロック制御を行います[cite: 19, 20]。

* `doLock == true` の場合は `dataObj._SetLockAsync()`、`false` の場合は `dataObj._SetUnLockAsync()` を実行します
* 取得した `LockStatus` を `NxOperationResult<TKey>` に包んで返却します（`lockStatus.HasError` が `true` の場合は `OperationErrorCode = ServerException` を付与）[cite: 19, 20]

---

## 5. 継承先コントローラーの拡張フック一覧

具象コントローラー側で業務ロジックや独自のID採番・表示列が必要な場合は、以下の `virtual` / `abstract` メソッドをオーバーライドします[cite: 19, 20]。

| メソッド名 | 呼び出しタイミング | 主な用途 |
| :--- | :--- | :--- |
| `CreateMgrInstance(Guid userId)` | `CreateObjMgrAsync` 内（必須実装） | エンティティ固有のサーバー側マネージャーインスタンスの生成（必要に応じて `_tenantCode` も渡す） |
| `AddCatalogColumns(obj, row)` | `Catalog` の行生成時 | カタログ一覧に追加の独自カラム値を含める |
| `EnsureIDForSave(obj, tran)` | `SaveAsync` の新規保存・競合分岐時 | 連番採番テーブル等を用いた独自ID採番ロジックの実装 |
| `BeforeSaveProcess(obj, workingRaw, tran)` | `SaveAsync` の `JsonToTblAsync` 直前 | 保存前の業務整合性チェックや `workingRaw` の加工（失敗時はロールバック） |
| `AfterSaveProcess(obj, workingRaw, tran)` | `SaveAsync` のロック再書込直後・コミット前 | 関連テーブル更新、履歴記録、集計更新などの同一トランザクション処理 |
| `BeforeDeleteProcess(obj, tran)` | `DeleteInTranAsync` の削除実行直前 | 削除可否の追加チェックや関連データの事前処理（失敗時はロールバック） |
| `AfterDeleteProcess(DataID, tran)` | `DeleteInTranAsync` の削除実行直後・コミット前 | 削除後の関連データ整理やログ記録などの同一トランザクション処理[cite: 19, 20]

---

## 6. 必要モジュールと前提要素（サーバーコントローラー側）

`NxDataController<T, TKey>` を用いてサーバー側CRUD・同期配信・排他制御を構成する場合の必要モジュールと前提要素は以下の通りです[cite: 19, 20, 21, 22]。

* **コントローラー・スキーマキャッシュ・DBスキーマ取得基盤**
  * `NxDataController.cs` (`NxDataController<T, TKey>`): カタログ、同期、ロック、保存、名称変更、削除の各エンドポイントと共通パイプライン
  * `NxSchemaCache.cs` (`NxSchemaCache`): プロセス内での `NxTypeMap` キャッシュ管理（`GetAsync` / `Invalidate`）
  * `DBSchemaProvider.cs` (`IDatabaseSchemaProvider`, `DatabaseSchemaProvider`): PostgreSQL の `information_schema` からテーブル・カラム・PK・FK情報を取得し、`ConvertedTableSchema` へ変換
* **認証基盤と `tenant_code` / `user_id` 解決**
  * 試験利用や標準構成では `NxRebuild` 標準の認証基盤をそのまま利用できます。企業システム組み込み時は企業側の認証基盤を利用し、抽象クラス（`NxDataController`）から `tenant_code`（`Guid`）と `user_id`（`Guid`）を取得できるよう解決処理を調整してください
  * コントローラーおよびサーバー側マネージャーの双方が `_tenantCode` と `_userID` を一貫して参照できる形にしておきます
* **共有基盤・エンティティ・サーバー側マネージャー実装**
  * `NxRebuild.shared` 側の `BaseDataObj<TKey>` 派生クラス（`[NxObjsMetaData]` 付与）、`NxValidator<TKey>`、`NxTypeMapper`、`NxOperationResult<TKey>`、`LockState`、`NxDataType`、`RecordQuery` / `Condition`
  * サーバー側マネージャー（`IsrvBaseDataObjMgr<T, TKey>` 実装クラス）および `Npgsql` / `Dapper` / 接続文字列設定（`DefaultConnection`）[cite: 19, 20, 21, 22]

---

## 7. サーバーCRUD構築の一連の流れ（新規エンティティ追加手順）

PostgreSQL 側にテーブル・主キー・外部キー・`tenant_code` 等の管理カラムが構築済みである前提で、新規エンティティのサーバーCRUDを立ち上げる標準手順は以下の通りです[cite: 19, 20, 22]。

### 7.1 必要なファイル構成と責務

| レイヤー / 配置先 | ファイル / クラス種別 | 主な責務 |
| :--- | :--- | :--- |
| `NxRebuild.shared`（エンティティ） | `BaseDataObj<TKey>` 派生クラス | エンティティ定義および `[NxObjsMetaData(...)]` 属性の付与 |
| `NxRebuild.shared`（検証・任意） | `NxValidator<TKey>` 派生クラス | エンティティ固有の保存・削除・リネーム制約の実装 |
| 認証基盤（標準または企業実装） | 認証プロバイダ / ユーザー解決処理 | 認証状態の検証および `tenant_code` / `user_id` の解決・提供 |
| `NxRebuild.Api`（共通基盤） | `DatabaseSchemaProvider` / `NxSchemaCache` | PostgreSQL スキーマ取得、`NxTypeMap` キャッシュ |
| `NxRebuild.Api`（サーバーMgr） | `IsrvBaseDataObjMgr<T, TKey>` 実装クラス | `tenant_code` / `user_id` を踏まえた条件ロード、ID採番、削除処理の実行 |
| `NxRebuild.Api`（コントローラー） | `NxDataController<T, TKey>` 継承クラス | APIルーティング定義、`CreateMgrInstance` 実装、必要フックのオーバーライド[cite: 19, 20, 21, 22]

### 7.2 メタデータの定義（`NxObjsMetaDataAttribute`）
`NxDataController<T, TKey>` と `NxValidator<TKey>` は `NxObjsMetaReader.Read(...)` でメタデータを読み取るため、実際の PostgreSQL スキーマと一致するカラム名・テーブル名を指定します[cite: 19, 20]。

* **基本テーブル・識別子**：`PrimaryTable`、`PriTblPKColList`、`IdCol`、`ParentIDCol`、`NameCol`、`DataTypeCol`
* **管理・ロック・同期カラム**：`TenantCodeCol`（`tenant_code`）、`UpdateAtCol`、`LockedAtCol`、`LockedByCol`
* **明細・集計・ワークテーブル**：`DetailTableList`、`DetailTblPKJson`（テーブル名とPK列配列のJSONマップ）、`InfoTable`、`WorkPriTable`、`WorkDtlTblList`
* **スキーマ更新時の注意**：テーブルやカラムを変更した際は、`NxSchemaCache.Invalidate()` を呼び出すかアプリケーションを再起動して `NxTypeMap` を再構築します[cite: 19, 20, 21]

### 7.3 クラス継承と実装パターン
基本CRUDパイプラインは基底クラスに集約されているため、具象コントローラーではルート属性と `CreateMgrInstance`（および `tenant_code` / `user_id` 解決の接続）を基本構成とし、業務要件に応じてフックやバリデータを追加します[cite: 19, 20]。

```csharp
[ApiController]
[Route("api/[controller]")]
public class SampleEntityController : NxDataController<SampleEntityObj, Guid> {
    public SampleEntityController(
        IConfiguration config,
        IDatabaseSchemaProvider schemaProvider
        /* 必要に応じて認証サービス等 */)
        : base(config, schemaProvider) {
    }

    protected override IsrvBaseDataObjMgr<SampleEntityObj, Guid> CreateMgrInstance(Guid userId) {
        // 基底クラスが確保したリクエスト専用接続（_db）、_tenantCode、userId を渡して生成
        return new SampleEntitySrvMgr(_db, _tenantCode, userId);
    }

    // 必要に応じて拡張フックのみをオーバーライド
    // protected override Task<NxOperationResult<Guid>> BeforeSaveProcess(...) { ... }
}

```

### 7.4 構築・疎通確認ステップ

1. **DBスキーマ準備**：PostgreSQL に親テーブル・明細テーブル・PK/FK・`tenant_code`・更新日時／ロック列を作成し、`DatabaseSchemaProvider` で取得できる状態にします
2. **認証基盤と `tenant_code` / `user_id` 取得の確認**：試験時は `NxRebuild` 標準の認証基盤をそのまま使い、企業システム組み込み時は企業側の認証基盤から `tenant_code` と `user_id` を取得できるよう抽象クラス側の解決処理を調整します
3. **エンティティ・メタデータ作成**：`NxRebuild.shared` に `BaseDataObj<TKey>` 派生クラスと `[NxObjsMetaData(...)]` を定義します（固有検証が必要な場合は `NxValidator<TKey>` 派生クラスも作成）
4. **サーバー側マネージャー実装**：`IsrvBaseDataObjMgr<T, TKey>` を実装し、条件ロード（`InitializeAsync`）、新規ID採番（`_GenerateDataID`）、削除処理（`DeleteDataAsync`）を記述します
5. **具象コントローラー作成**：`NxDataController<T, TKey>` を継承し、`CreateMgrInstance` と必要な拡張フックを実装します
6. **エンドポイント動作確認**：`GET catalog` → `GET sync/{refreshedAt}` → `POST DataOpenLatest` → `POST Save/{dataId}` → `POST ReName/{dataId}/{newName}` → `POST Delete` → `POST SetLockStatus` の順に疎通を確認し、テナント強制・ロック制御・競合時分岐が意図通り動作することを検証します



```