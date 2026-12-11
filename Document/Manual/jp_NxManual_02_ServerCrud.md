
# 同期クラスの概要と処理の流れ・返り値仕様

## 1. 概要

`SyncBaseDataObj<TKey>` および `SyncBaseDataObjMgr<TBase, TSync, TKey>` は、ローカルCRUDを担う `BaseDataObj<TKey>`・`BaseDataObjMgr<T, TKey>` を内包し、**サーバーとのデータ同期**および排他制御（ロック）の機能を追加する同期用クラス群です。UIや呼び出し元からは原則としてインターフェース（`ISyncBaseDataObj<TKey>` / `IBaseDataObj<TKey>`、`ISyncBaseDataObjMgr<TBase, TSync, TKey>` / `IBaseDataObjMgr<TBase, TKey>`）経由で扱い、ローカルCRUDと極力違いを意識せずに操作できるよう設計されています。

ただし、ネットワーク通信やサーバー側での排他制御が介在するため、**通信エラーやロック（編集権）の取得失敗・競合など、ローカル完結時には発生しない結果や返り値（`NxOperationResult<TKey>` / `LockStatus` / `NxChunkSyncResult<TKey>` 等）が増えます**。DB側のロールバックやローカル反映は `SyncBaseDataObj`・`SyncBaseDataObjMgr` 側が行うため、クライアントおよび UI 側ではこれらの返り値を確認したうえで、UIの状態管理や後続の画面制御（競合分岐時のID・表示状態の追従や元IDアイテムの復元反映、削除失敗IDの画面反映・選択解除、ユーザーへの通知や再試行案内など）を行ってください。

また、初期ロード（`InitializeAsync`）や更新・保存・削除・ロック操作などの実行中は `NxSyncControl` によってバックグラウンド同期が一時停止または同期枠制御されます。`DataChanged` イベントのハンドラ内では `PauseAsync()` を伴う処理（保存や削除など）を `await` するとデッドロックの原因になるため、再描画などの軽量な処理にとどめてください。

---

## 2. 同期処理の具体的な流れ

### 2.1 一覧・初期データのロード（`InitializeAsync`）

1. `NxSyncControl.For(DBcon).PauseAsync()` で同期処理を一時停止します。
2. 内部の `_baseDataObjMgr.InitializeAsync(q)` を呼び出し、ローカルDBからレコードを読み込みます。
3. 読み込まれた各 `TBase` オブジェクトを `CreateSyncWrapper` 経由で `TSync` ラッパーに内包したリストへ差し替え、`SetParentAll()` で親子関係を設定します。

### 2.2 編集開始〜ロック取得（`DataOpenAsync`）

1. `NxSyncControl.For(DBcon).PauseAsync()` で同期を一時停止し、クライアント側でローカルバリデーション（`OperationType.LocalEdit`）を行います。
2. サーバーの `{ApiRoute}/DataOpenLatest` エンドポイントへ `DataID` を送信し、対象データのロック取得と最新データを要求します。
3. サーバー側でロック可否を確認し、編集可能であれば最新データ（`SyncItems`）と `LockStatus` を返します（他ユーザーがロック中の場合やエラー時は `Success == false` またはロック不可の状態が返ります）。
4. クライアント側は受信した最新データ（`SyncItems` の先頭要素）をトランザクション内で `JsonToTblAsync` によりローカルDBへ反映し、ロック情報を更新して `_dataObj._UpdatePropertiesFromTblAsync()` と `_dataObj.DataOpenAsync()` を実行します。

### 2.3 保存（`SaveAsync`）

1. `NxSyncControl.For(DBcon).PauseAsync()` で同期を一時停止し、ローカルDBのトランザクションを開始します。
2. 現在のID（`sendId = _dataObj.DataID`）を保持したうえで、ローカル側で保存用ID（`newID = _dataObj.EnsureIDForSave(tran)`）を確定し、`workingRaw` および `subTables` の対象ID列へ反映します。
3. ワーク側ディテールの整理（`_SyncAndDeleteWorkingDetailsAsync`）、ワークテーブルへの保存（`SaveWorkingAsync`）、およびワークテーブル分離構成（`W_primaryTblName != _primaryTableName`）における本テーブルへの反映（`SaveQueryExec`）をローカル先行で実行します。
4. ローカル保存後の状態から `TblToJson(newID, tran)` で JSON を生成し、クライアント側バリデーション（`_Validate(OperationType.Save, postJson)`）を通したうえで `{ApiRoute}/Save/{sendId}` へ送信します。
5. サーバー側（`NxDataController.SaveAsync`）でロック状態を確認し、競合を検知した場合の挙動は `ShouldBranchOnSave` とコントローラーの `AllowBranchOnSave` プロパティに従います：
   * **`AllowBranchOnSave == true`（既定）**：既存データの保存で競合を検出した場合、既存データを上書きせず新規オブジェクトに切り替えて新IDを採番し、別データとして新規保存します（`DataBranched = true`、`NewID = realID`）。
   * **`AllowBranchOnSave == false`**：競合を検出した場合、保存・書き込みを行わずエラー（`BadRequest` / `NxValidationErrorCode.LockedByOther`）を返却します。
6. クライアント側では、サーバー応答が失敗（`!op.Success`）の場合はローカルDBトランザクションをロールバックして `op` をそのまま返します。成功時は API からのブランチ応答（`conflictSaved = !isNewSave && op.DataBranched`）に基づいて挙動を決定し、`ApplyWorkingToRaw` や `op.RawData` の反映（`newID` と `op.NewID` が異なる場合の `_UpdateDetailIDExec`・`UpdateRawDataToTbl`・ワーキングメモリ再構築）を行ってトランザクションをコミットします。通信失敗・パースエラー・例外発生時はトランザクションをロールバックします。
7. `PauseAsync()` 解除後、API応答に基づく競合分岐保存（`conflictSaved == true`）が発生していた場合は `OnDataBranchedAsync(sendId)` コールバック（`SyncBaseDataObjMgr` では `RestoreBranchedSourceAsync` 経由で `SyncOnDemandAsync` を呼び出し）を実行し、元ID（`sendId`）側のアイテムをサーバー正本から再構築・復元します。

### 2.4 名称変更（`ReNameAsync`）

1. `NxSyncControl.For(DBcon).PauseAsync()` で同期を一時停止し、名称変更のバリデーション（`OperationType.Rename`）を行います。
2. `{ApiRoute}/ReName/{DataID}/{newName}` を呼び出し、サーバー側でロック確認・DB更新を実行させます。
3. サーバーから返却された `op.RawData` を `UpdateRawDataToTbl` でローカルDBとオブジェクトへ反映します。

### 2.5 削除（`DeleteDataAsync`）

1. `NxSyncControl.For(DBcon).PauseAsync()` で同期を一時停止し、削除対象IDリストを `{ApiRoute}/Delete` へ送信します。
2. サーバー側で各データのバリデーション・ロック確認・削除処理を実行し、削除できなかったIDがあれば `FailedIds` として返します。
3. サーバー側でエラー（`!op.Success`）の場合はローカル削除を行わずそのまま結果を返します。成功したIDのうち `FailedIds` に含まれないものだけをローカル側（`_DeleteDataObjFromListAsync`）から削除し、ローカル削除で失敗したIDも `FailedIds` に含めて返却します。

### 2.6 ロック操作・編集終了（`SetLockAsync` / `SetUnLockAsync` / `DataCloseAsync`）

1. `SetLockAsync` / `SetUnLockAsync` は `{ApiRoute}/SetLockStatus`（`doLock = true / false`）を呼び出し、返却された `op.LockStatus` のロック日時・ロックユーザーを `UpdateRawDataToTbl` でローカルDBへ反映します。
2. `DataCloseAsync` は `{ApiRoute}/SetLockStatus`（`doLock = false`）でサーバー側のロック解除を要求し、解除が確定（`op.Success` かつ `lockStatus != null && !lockStatus.IsLocked && !lockStatus.HasError`）した場合のみ `_dataObj.DataCloseAsync()` と `_UpdatePropertiesFromTblAsync()` を実行します。ロック解除に失敗した場合はローカル側のクローズ処理を行いません。

### 2.7 データの同期・取得（`LoadCatalog` / `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`）

1. **カタログ取得（`LoadCatalog`）**：`{ApiRoute}/catalog` から一覧やツリー表示に必要な最小限のデータを取得し、`CreateNewDataObj` でオブジェクトを生成してローカルリストへ反映します。このとき、元の `DataType` と一致するオブジェクト（フォルダ等の別種別を除く）は `DataType` が `NxDataType.Catalog` に設定されます。UIや呼び出し元では `DataType` を確認し、`Catalog` 状態のデータに対して詳細操作やコピー（`SendDataAsync` 時は内部で個別同期が行われます）などを行う場合は、必要に応じて `SyncOnDemandAsync` で本データを取得してください。
2. **差分・条件指定同期（`SyncData` / `SyncDataCore`）**：引数なしの `SyncData()` は `SyncData(null)` を呼び出し、前回の `Refreshed_at` を基準に `{ApiRoute}/sync/{refreshed_at:O}` から差分を取得します。`RecordQuery` を渡した場合は `refreshed_at` を `DateTime.MinValue` 扱いとし、`pageIndex`・`pageSize`・`ids` をクエリパラメータとして付与して取得します。取得した `SyncItems` はトランザクション内で `JsonToTblAsync` によりローカルDBへ反映され、その後 `SetParentAll()` で親子関係を再構築し、`DataChanged` イベントを発火します。なお、`UpdatedAt == DateTime.MaxValue && LockedAt == DateTime.MinValue` のデータはサーバー側で削除済みとして扱われ、ローカルからも削除されます。
3. **分割同期・オンデマンド同期（`SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`）**：件数が多い場合は `SyncPageAsync`（1ページ単位）や `SyncAllChunksAsync`（全ページ順次）で段階的に同期できます。特定IDが急に必要になった場合は `SyncOnDemandAsync(targetIds)` を呼び出し、割り込み要求フラグ（`_onDemandRequested`）を立てて同期枠を確保したうえで優先同期を行います。

---

## 3. 各メソッドの返り値と判定の仕組み

### 3.1 `NxOperationResult<TKey>`

同期系の多くのメソッドで返却される共通の結果クラスです。

* **成功判定（`Success`）**
  * `ValidationErrorCode == NxValidationErrorCode.None` かつ `OperationErrorCode == NxOperationErrorCode.None` の場合に `true` となります
  * いずれかのエラーコードが立っている場合は `false` となるため、呼び出し元では結果の成否やエラーコード／`LockStatus` を確認してください
* **競合分岐フラグ（`DataBranched`）**
  * 既存データの保存時にサーバー側で競合が検知され、上書きせずに別IDで新規保存された場合に `true` となります
* **ID・更新日時（`NewID` / `UpdateAt`）**
  * `SaveAsync` 等の結果として確定IDや更新日時が格納されます
* **削除失敗ID一覧（`FailedIds`）**
  * 削除処理で失敗した対象IDの一覧が格納されます
* **ロック状態（`LockStatus`）**
  * ロック取得・解除や `DataOpenAsync` / `DataCloseAsync` 等の際にサーバー側のロック状態が格納されます
* **データ本体・同期情報（`RawData` / `SyncItems` / `RefreshedAt` / ページング情報）**
  * サーバー側更新後の生データ（`RawData`）、同期／最新データ取得時のJSONアイテム群（`SyncItems`）、基準日時（`RefreshedAt`）、ページング情報（`PageIndex`、`TotalCount`、`TotalPageCnt`）が格納されます
* **メッセージ（`Message`）**
  * UI表示やログ出力用のメッセージが格納されます

### 3.2 `LockStatus`

サーバー側のロック情報と、要求元ユーザー（`lockReqUsr`）基準での判定プロパティを持ちます（デフォルトのタイムアウトは10分）。

* `IsTimeValid`：ロック時刻（`Locked_at`）が有効期限内か
* `IsMine`：ロック保持者（`LockedByUserId`）が自分（`lockReqUsr`）か
* `CanEdit`：他人ロック中でなければ `true`（`!IsLockedForEdit`）
* `CanSave`：レコード未存在（`!Exists`）または「期限内の自分ロック」であれば `true`
* `Result`：`DbError`、`RecordNone`、`LockedByOther`、`Success` のいずれかを返します

### 3.3 `NxChunkSyncResult<TKey>`

`SyncPageAsync` および `SyncAllChunksAsync` の返り値です。

* `Success`：チャンク同期処理が正常に進んだか
* `Completed`：全ページの同期が完了したか
* `InterruptedByOnDemand`：オンデマンド同期要求（`_onDemandRequested`）によって中断したか
* `NextPageIndex`：次に同期すべきページ番号
* `SyncedCount` / `TotalCount`：今回同期した件数と総件数
* `RefreshedAt` / `Message`：同期基準日時とメッセージ

### 3.4 メソッド別 返り値一覧

| メソッド（Mgr / Obj） | 返り値 | 確認すべきポイント |
| :--- | :--- | :--- |
| `DataOpenAsync()` | `Task<NxOperationResult<TKey>>` | 編集開始時のロック取得と最新データ反映の結果を返します。`Success == false` または編集不可（他人ロック等）の場合は編集へ進まない制御が必要です |
| `SaveAsync(workingRaw, subTables)` | `Task<NxOperationResult<TKey>>` | ローカル保存＋サーバー反映の結果を返します。`Success == false` 時はローカル側もロールバックされます。`Success == true` かつ `DataBranched == true` 時は別ID（`NewID`）で保存され、`OnDataBranchedAsync` 経由で元ID側の復元同期が走るため、UI側のID・表示状態の追従が必要です |
| `ReNameAsync(newName)` | `Task<NxOperationResult<TKey>>` | サーバー側ロック確認・名称更新とローカル反映の結果を返します。`Success` と `RawData` を確認してください |
| `SetLockAsync()` / `SetUnLockAsync()` | `Task<NxOperationResult<TKey>>` | ロック取得／解除要求の結果を返します。通信失敗やサーバー側エラー時は `OperationErrorCode` や `LockStatus` を確認してください |
| `DataCloseAsync()` | `Task<NxOperationResult<TKey>>` | サーバー側ロック解除の確認とローカル側の編集終了処理の結果を返します。ロック解除失敗時はローカルのクローズ処理を行いません |
| `DeleteDataAsync(...)` | `Task<NxOperationResult<TKey>>` | サーバー側削除および成功分のローカル削除結果を返します。API側失敗時はローカル削除を行わず、一部失敗時は `FailedIds` に失敗対象IDが残ります |
| `LoadCatalog(query)` | `Task<NxOperationResult<TKey>>` | カタログ取得・一覧反映の結果を返します。取得されたオブジェクト（別種別を除く）は `DataType == NxDataType.Catalog` となるため、詳細操作前の個別同期要否を `DataType` で判定してください |
| `SyncData()` / `SyncData(query)` | `Task<NxOperationResult<TKey>>` | 差分または条件指定同期の結果を返します。他操作中などで同期枠が取れなかった場合は通信を行わずスキップメッセージを返します |
| `SyncOnDemandAsync(targetIds)` | `Task<NxOperationResult<TKey>>` | 指定ID群の優先同期結果を返します。対象IDが空の場合は通信を行わずそのまま正常系の `NxOperationResult<TKey>` を返します |
| `SyncPageAsync(...)` / `SyncAllChunksAsync(...)` | `Task<NxChunkSyncResult<TKey>>` | ページ単位／全ページ分割同期の進行結果を返します。`Completed`、`InterruptedByOnDemand`、`NextPageIndex` を見て継続・中断・完了を判断してください |

---

## 4. 必要モジュールと前提要素（サーバー同期・排他制御）

`SyncBaseDataObj`・`SyncBaseDataObjMgr` を用いてサーバー同期および排他制御を行う場合、ローカルCRUDのコア要素に加えて以下のモジュールや前提要素が必要です（サーバー側のAPIコントローラー実装・仕様については別途 `Manual03` で扱います）。

* **同期基盤クラス・スケジューラ**
  * `SyncBaseDataObj.cs` (`SyncBaseDataObj<TKey>`, `ISyncBaseDataObj<TKey>`)
  * `SyncBaseDataObjMgr.cs` (`SyncBaseDataObjMgr<TBase, TSync, TKey>`, `ISyncBaseDataObjMgr<TBase, TSync, TKey>`, `INotifyDataChanged`, `NxChunkSyncResult<TKey>`)
  * `SyncScheduler.cs` (`SyncScheduler<TKey>`): 定期同期の実行間隔や開始・停止を制御するスケジューラ（同期処理自体はデリゲートで委譲）
* **ローカルDB状態・型マッピング・バリデーション基盤**
  * `InMemoryDatabaseState.cs` (`InMemoryDatabaseState`): スキーマJSONからのSQLiteインメモリDB初期化、外部キー有効化、マスタデータ投入、および `NxTypeMapper.Set(...)` による型正本ロードを担当
  * `NxTypeMapper.cs` (`NxTypeMapper`, `NxTypeMap`, `NxTypeMapBuilder`): PostgreSQL型からSQLite型・C#型への変換と値の矯正
  * `NxValidator.cs` (`NxValidator<TKey>`, `NxValidationErrorCode`, `NxValidationResult`): `Save` / `Delete` / `Rename` / `Sync` / `Import` / `LocalEdit` などの検証基盤
* **通信・ロック・レスポンスDTOおよびAPIエンドポイント**
  * `NetworkErrorHandler.cs` (`NxHttpClientFactory`, `NetworkErrorHandler`): `HttpClient` 生成とGET時の簡易リトライ・ネットワークダウン時の `503 ServiceUnavailable` 変換
  * `LockState.cs` (`LockCommand<TKey>`, `LockResult`, `LockStatus`, `DataOpenResult`): ロックコマンドおよびロック状態・有効期限・判定プロパティ
  * `APIResponseDtos.cs` (`NxOperationErrorCode`, `SyncItem<TKey>`, `NxOperationResult<TKey>`): 同期・CRUD・競合分岐・ページング・エラーコード等の共通DTO
  * `ConvertedDBScms.cs` (`ForeignKeyInfo`, `ConvertedTableSchema`, `ConvertedColumnInfo`) および `NxDataType.cs` (`NxDataType`)
  * `CustomAuthStateProvider`（認証状態取得）と、サーバー側の各エンドポイント（`ApiRoute` 配下の `/catalog`, `/sync/{refreshed_at}`, `/Save/{id}`, `/DataOpenLatest`, `/SetLockStatus`, `/ReName/{id}/{newName}`, `/Delete` および `/api/GetScm/data/{tableName}/{tenant_code}` 等）
* **エンティティ／マネージャー実装**
  * `[NxObjsMetaData]` を付与した具象 `BaseDataObj<TKey>` / `BaseDataObjMgr<T, TKey>` と、それに紐づく `SyncBaseDataObj<TKey>` / `SyncBaseDataObjMgr<TBase, TSync, TKey>` 派生クラス（`ApiRoute` の実装が必須）
