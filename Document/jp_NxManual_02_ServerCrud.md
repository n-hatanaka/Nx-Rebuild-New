# 同期クラスの概要と処理の流れ・返り値仕様

## 1. 概要

`SyncBaseDataObj` および `SyncBaseDataObjMgr` は、`BaseDataObj`・`BaseDataObjMgr` に対して**サーバーとのデータ同期**および**排他制御（ロック）**の機能を追加した CRUD クラスです。基本的な使い方は `BaseDataObj`・`BaseDataObjMgr` と同様であり、極力違いを意識せずに扱えるように設計されています[span_0](start_span)[span_0](end_span)[span_1](start_span)[span_1](end_span)。

ただし、ネットワーク通信やサーバー側での排他制御が介在するため、**通信エラーやロック（編集権）の取得失敗・競合など、ローカル完結時には発生しない結果や返り値（`NxOperationResult` / `LockStatus` / `NxChunkSyncResult` 等）が増えます**。クライアントおよび UI 側では、これらの返り値を確認したうえで後続処理（ロールバック、別データ扱い、失敗IDのハンドリング、ユーザーへの通知など）を記述する必要があります[span_2](start_span)[span_2](end_span)[span_3](start_span)[span_3](end_span)[span_4](start_span)[span_4](end_span)[span_5](start_span)[span_5](end_span)[span_6](start_span)[span_6](end_span)。

---

## 2. 同期処理の具体的な流れ

### 2.1 編集開始〜ロック取得（`DataOpenAsync`）
1. クライアント側で編集対象のローカルバリデーション（`LocalEdit`）を行う[span_7](start_span)[span_7](end_span)。
2. サーバーの `DataOpenLatest` エンドポイントを呼び出し、対象データのロック取得を要求する[span_8](start_span)[span_8](end_span)[span_9](start_span)[span_9](end_span)。
3. サーバー側でロック可否を確認し、編集可能であれば最新データを取得してクライアントへ返す（他ユーザーがロック中の場合は編集権なしの結果を返す）[span_10](start_span)[span_10](end_span)[span_11](start_span)[span_11](end_span)。
4. クライアント側は受信した最新データをローカルDBへ反映し、ロック情報を更新して編集可能状態にする[span_12](start_span)[span_12](end_span)。

### 2.2 保存（`SaveAsync`）
1. 同期処理を一時停止（`NxSyncControl`）し、ローカルDBのトランザクションを開始する[span_13](start_span)[span_13](end_span)[span_14](start_span)[span_14](end_span)。
2. 新規データの場合はIDを採番し、ワークテーブル（および本テーブル）へローカル保存を行う[span_15](start_span)[span_15](end_span)。
3. 保存対象データを JSON 化し、サーバーの `Save` エンドポイントへ送信する[span_16](start_span)[span_16](end_span)[span_17](start_span)[span_17](end_span)。
4. サーバー側でロック状態を確認し、他ユーザーによる更新・ロック競合を検知した場合は既存データを上書きせず新規IDを採番して保存する[span_18](start_span)[span_18](end_span)[span_19](start_span)[span_19](end_span)。
5. サーバー側でDB更新を実行し、更新後のデータやID・更新日時をクライアントへ返す[span_20](start_span)[span_20](end_span)[span_21](start_span)[span_21](end_span)。
6. クライアント側はサーバーの応答結果をローカルDBとオブジェクトに反映してコミットする（通信失敗やサーバー側エラー時はローカル側をロールバックする）[span_22](start_span)[span_22](end_span)。

### 2.3 名称変更（`ReNameAsync`）
1. クライアント側で名称変更のバリデーションを行う[span_23](start_span)[span_23](end_span)。
2. サーバーの `ReName` エンドポイントを呼び出し、サーバー側でロック確認・DB更新を実行させる[span_24](start_span)[span_24](end_span)[span_25](start_span)[span_25](end_span)。
3. 更新結果が返ったら、クライアント側のローカルDBとオブジェクトへ反映する[span_26](start_span)[span_26](end_span)。

### 2.4 削除（`DeleteDataAsync` / `Delete`）
1. 削除対象IDリストをサーバーの `Delete` エンドポイントへ送信する[span_27](start_span)[span_27](end_span)[span_28](start_span)[span_28](end_span)。
2. サーバー側で各データのバリデーション・ロック取得・トランザクション内での削除処理を実行し、失敗したIDがあれば `FailedIds` として返す[span_29](start_span)[span_29](end_span)。
3. クライアント側は、サーバー側で削除に成功したIDのみをローカルリスト／DBから削除し、残りの失敗IDやエラー情報を返り値として返す[span_30](start_span)[span_30](end_span)。

### 2.5 編集終了〜ロック解除（`DataCloseAsync` / `SetLockAsync` / `SetUnLockAsync`）
1. クライアントからサーバーへロック解除（またはロック取得）を要求する[span_31](start_span)[span_31](end_span)[span_32](start_span)[span_32](end_span)。
2. サーバー側でロック状態を更新して結果を返す[span_33](start_span)[span_33](end_span)[span_34](start_span)[span_34](end_span)。
3. クライアント側はロック解除が確定したことを確認してから、ローカル側の編集終了処理・状態更新を行う[span_35](start_span)[span_35](end_span)。

### 2.6 データの同期・取得（`LoadCatalog` / `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`）
1. **カタログ取得（`LoadCatalog`）**：一覧やツリー表示に必要な最小限の項目を先に取得し、表示スタンバイ状態を作る。このとき生成されるオブジェクトは `BaseDataObj`（データエンティティ本体）そのものであるが、完全なデータ同期が完了するまでは `DataType` が `Catalog`（フォルダ等の別種別を除く）となっている。そのため、クライアントおよび UI 側は対象オブジェクトの種別（`DataType`）を確認し、`Catalog` 状態のデータに対して操作や詳細処理を行う場合は、事前にマネージャーのオンデマンド同期機能（`SyncOnDemandAsync`）で個別同期を完了させてから各処理を実行する必要がある[span_36](start_span)[span_36](end_span)[span_37](start_span)[span_37](end_span)[span_38](start_span)[span_38](end_span)。
2. **差分・通常同期（`SyncData`）**：前回の同期日時以降に変更・ロック更新があったデータをサーバーから取得し、ローカルDBとオブジェクト一覧へ反映して親子関係を再構築する[span_39](start_span)[span_39](end_span)[span_40](start_span)[span_40](end_span)。
3. **分割同期・オンデマンド同期（`SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`）**：件数が多い場合はページ単位で段階的に取得し、特定IDが急に必要になった場合はオンデマンド同期で優先取得する[span_41](start_span)[span_41](end_span)。

---

## 3. 各メソッドの返り値と判定の仕組み

### 3.1 `NxOperationResult<TKey>`
同期系の多くのメソッドで返却される共通の結果クラスです[span_42](start_span)[span_42](end_span)[span_43](start_span)[span_43](end_span)[span_44](start_span)[span_44](end_span)。

* **成功判定（`Success`）**
  * `ValidationErrorCode == NxValidationErrorCode.None` かつ `OperationErrorCode == NxOperationErrorCode.None` の場合に `true` となる
  * いずれかのエラーコードが立っている場合は `false` となるため、呼び出し元では結果の成否やエラーコード／`LockStatus` を確認する[span_45](start_span)[span_45](end_span)[span_46](start_span)[span_46](end_span)[span_47](start_span)[span_47](end_span)
* **競合分岐フラグ（`DataBranched`）**
  * 保存時の競合により、既存データを上書きせず別IDで新規保存された場合に `true` となる[span_48](start_span)[span_48](end_span)[span_49](start_span)[span_49](end_span)[span_50](start_span)[span_50](end_span)
* **ID・更新日時（`NewID` / `UpdateAt`）**
  * `SaveAsync` や `ReNameAsync` 等の結果として確定IDや更新日時が格納される[span_51](start_span)[span_51](end_span)[span_52](start_span)[span_52](end_span)[span_53](start_span)[span_53](end_span)
* **削除失敗ID一覧（`FailedIds`）**
  * 削除処理で失敗した対象IDの一覧が格納される[span_54](start_span)[span_54](end_span)[span_55](start_span)[span_55](end_span)[span_56](start_span)[span_56](end_span)
* **ロック状態（`LockStatus`）**
  * ロック取得・解除や `DataOpenAsync` 等の際にサーバー側のロック状態が格納される[span_57](start_span)[span_57](end_span)[span_58](start_span)[span_58](end_span)
* **データ本体・同期情報（`RawData` / `SyncItems` / `RefreshedAt` / ページング情報）**
  * サーバー側更新後の生データ（`RawData`）、同期／最新データ取得時のJSONアイテム群（`SyncItems`）、基準日時（`RefreshedAt`）、ページング情報（`PageIndex`、`TotalCount`、`TotalPageCnt`）が格納される[span_59](start_span)[span_59](end_span)[span_60](start_span)[span_60](end_span)[span_61](start_span)[span_61](end_span)[span_62](start_span)[span_62](end_span)
* **メッセージ（`Message`）**
  * UI表示やログ出力用のメッセージが格納される[span_63](start_span)[span_63](end_span)[span_64](start_span)[span_64](end_span)[span_65](start_span)[span_65](end_span)

### 3.2 `LockStatus`
サーバー側のロック情報と、要求元ユーザー（`lockReqUsr`）基準での判定プロパティを持ちます（デフォルトのタイムアウトは10分）[span_66](start_span)[span_66](end_span)。

* `IsTimeValid`：ロック時刻（`Locked_at`）が有効期限内か[span_67](start_span)[span_67](end_span)
* `IsMine`：ロック保持者（`LockedByUserId`）が自分（`lockReqUsr`）か[span_68](start_span)[span_68](end_span)
* `CanEdit`：他人ロック中でなければ `true`（`!IsLockedForEdit`）[span_69](start_span)[span_69](end_span)
* `CanSave`：レコード未存在（`!Exists`）または「期限内の自分ロック」であれば `true`[span_70](start_span)[span_70](end_span)
* `Result`：`DbError`、`RecordNone`、`LockedByOther`、`Success` のいずれかを返す[span_71](start_span)[span_71](end_span)

### 3.3 `NxChunkSyncResult<TKey>`
`SyncPageAsync` および `SyncAllChunksAsync` の返り値です[span_72](start_span)[span_72](end_span)[span_73](start_span)[span_73](end_span)。

* `Success`：チャンク同期処理が正常に進んだか[span_74](start_span)[span_74](end_span)
* `Completed`：全ページの同期が完了したか[span_75](start_span)[span_75](end_span)
* `InterruptedByOnDemand`：オンデマンド同期要求（`_onDemandRequested`）によって中断したか[span_76](start_span)[span_76](end_span)[span_77](start_span)[span_77](end_span)
* `NextPageIndex`：次に同期すべきページ番号[span_78](start_span)[span_78](end_span)
* `SyncedCount` / `TotalCount`：今回同期した件数と総件数[span_79](start_span)[span_79](end_span)
* `RefreshedAt` / `Message`：同期基準日時とメッセージ[span_80](start_span)[span_80](end_span)

### 3.4 メソッド別 返り値一覧

| メソッド（Mgr / Obj） | 返り値 | 確認すべきポイント |
| :--- | :--- | :--- |
| `DataOpenAsync()` | `Task<NxOperationResult<TKey>>` | 編集開始時のロック取得と最新データ反映の結果を返す。`Success == false` または編集不可（他人ロック等）の場合は編集へ進まない制御が必要[span_81](start_span)[span_81](end_span)[span_82](start_span)[span_82](end_span)[span_83](start_span)[span_83](end_span) |
| `SaveAsync(...)` | `Task<NxOperationResult<TKey>>` | ローカル保存＋サーバー反映の結果を返す。`Success == false` 時はローカル側もロールバックされる。`Success == true` かつ `DataBranched == true` 時は別ID（`NewID`）で保存されたため、UI側のID・表示状態の追従が必要[span_84](start_span)[span_84](end_span)[span_85](start_span)[span_85](end_span)[span_86](start_span)[span_86](end_span) |
| `ReNameAsync(newName)` | `Task<NxOperationResult<TKey>>` | サーバー側ロック確認・名称更新とローカル反映の結果を返す。`Success`、`RawData`、`UpdateAt` を確認する[span_87](start_span)[span_87](end_span)[span_88](start_span)[span_88](end_span)[span_89](start_span)[span_89](end_span) |
| `SetLockAsync()` / `SetUnLockAsync()` | `Task<NxOperationResult<TKey>>` | ロック取得／解除要求の結果を返す。通信失敗やサーバー側エラー時は `OperationErrorCode` や `LockStatus` を確認する[span_90](start_span)[span_90](end_span)[span_91](start_span)[span_91](end_span)[span_92](start_span)[span_92](end_span)[span_93](start_span)[span_93](end_span) |
| `DataCloseAsync()` | `Task<NxOperationResult<TKey>>` | サーバー側ロック解除の確認とローカル側の編集終了処理の結果を返す。ロック解除失敗時はローカルのクローズ処理を行わない[span_94](start_span)[span_94](end_span)[span_95](start_span)[span_95](end_span) |
| `DeleteDataAsync(...)` | `Task<NxOperationResult<TKey>>` | サーバー側削除および成功分のローカル削除結果を返す。全体失敗時は `Success == false`、一部失敗時は `FailedIds` に失敗対象IDが残る[span_96](start_span)[span_96](end_span)[span_97](start_span)[span_97](end_span)[span_98](start_span)[span_98](end_span) |
| `LoadCatalog(query)` | `Task<NxOperationResult<TKey>>` | カタログ取得・一覧反映の結果を返す。取得されたオブジェクトは `DataType == NxDataType.Catalog` となるため、詳細操作前の個別同期要否を `DataType` で判定する[span_99](start_span)[span_99](end_span)[span_100](start_span)[span_100](end_span)[span_101](start_span)[span_101](end_span)[span_102](start_span)[span_102](end_span) |
| `SyncData()` / `SyncData(query)` | `Task<NxOperationResult<TKey>>` | 差分または条件指定同期の結果を返す。他操作中などでスキップされた場合は通信を行わず `Message` を返す[span_103](start_span)[span_103](end_span)[span_104](start_span)[span_104](end_span)[span_105](start_span)[span_105](end_span) |
| `SyncOnDemandAsync(targetIds)` | `Task<NxOperationResult<TKey>>` | 指定ID群の優先同期結果を返す。対象IDが空の場合はそのまま正常系の `NxOperationResult<TKey>` を返す[span_106](start_span)[span_106](end_span)[span_107](start_span)[span_107](end_span) |
| `SyncPageAsync(...)` / `SyncAllChunksAsync(...)` | `Task<NxChunkSyncResult<TKey>>` | ページ単位／全ページ分割同期の進行結果を返す。`Completed`、`InterruptedByOnDemand`、`NextPageIndex` を見て継続・中断・完了を判断する[span_108](start_span)[span_108](end_span)[span_109](start_span)[span_109](end_span) |
