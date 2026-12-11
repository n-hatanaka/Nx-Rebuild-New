# Synchronization Classes: Overview, Processing Flow, and Return Value Specification

## 1. Overview

`SyncBaseDataObj<TKey>` and `SyncBaseDataObjMgr<TBase, TSync, TKey>` wrap the local CRUD classes `BaseDataObj<TKey>` and `BaseDataObjMgr<T, TKey>`, adding **server data synchronization** and **concurrency / lock control**. UI and callers generally interact through interfaces (`ISyncBaseDataObj<TKey>` / `IBaseDataObj<TKey>`, `ISyncBaseDataObjMgr<TBase, TSync, TKey>` / `IBaseDataObjMgr<TBase, TKey>`) so operations feel as close to local CRUD as possible.

Because network I/O and server-side lock checks are involved, **results and return values that do not occur in local-only execution—such as communication errors, lock acquisition failures, or edit conflicts (`NxOperationResult<TKey>` / `LockStatus` / `NxChunkSyncResult<TKey>`, etc.)—are introduced**. Database rollbacks and local state updates are handled by `SyncBaseDataObj` and `SyncBaseDataObjMgr`, while the client and UI must inspect these return values and manage **UI state and subsequent view behavior (following ID/display updates on conflict branching or restoring the original ID item, reflecting failed IDs or clearing selection on partial delete failure, notifying the user, or guiding retries)**.

During initial loading (`InitializeAsync`) and update, save, delete, or lock operations, background synchronization is paused or slot-controlled via `NxSyncControl`. Do not `await` operations that call `PauseAsync()` (such as saves or deletes) inside a `DataChanged` event handler, as that can cause a deadlock; keep `DataChanged` handlers lightweight, such as triggering a re-render.

---

## 2. Detailed Synchronization Flows

### 2.1 Loading Lists and Initial Data (`InitializeAsync`)

1. Pause synchronization with `NxSyncControl.For(DBcon).PauseAsync()`.
2. Load records from the local database via the inner `_baseDataObjMgr.InitializeAsync(q)`.
3. Replace the list with `TSync` wrappers created through `CreateSyncWrapper` around each `TBase` object, and establish parent-child links with `SetParentAll()`.

### 2.2 Starting Edit and Acquiring a Lock (`DataOpenAsync`)

1. Pause synchronization with `NxSyncControl.For(DBcon).PauseAsync()` and run client-side local validation (`OperationType.LocalEdit`).
2. Send `DataID` to `{ApiRoute}/DataOpenLatest` to request a lock and fetch the latest record.
3. On the server, verify lock eligibility and return the latest data (`SyncItems`) along with `LockStatus` (if locked by another user or if an error occurs, `Success == false` or editing is disallowed).
4. On the client, apply the returned latest data (first item of `SyncItems`) to the local database inside a transaction via `JsonToTblAsync`, update lock metadata, and run `_dataObj._UpdatePropertiesFromTblAsync()` followed by `_dataObj.DataOpenAsync()`.

### 2.3 Saving (`SaveAsync`)

1. Pause synchronization with `NxSyncControl.For(DBcon).PauseAsync()` and begin a local database transaction.
2. Capture the current ID (`sendId = _dataObj.DataID`), assign a local save ID (`newID = _dataObj.EnsureIDForSave(tran)`), and write `newID` to `workingRaw` and target ID columns in `subTables`.
3. Perform local-first persistence: clean up working detail rows (`_SyncAndDeleteWorkingDetailsAsync`), save to the working table (`SaveWorkingAsync`), and write to the main table (`SaveQueryExec`) when using separate working/main tables (`W_primaryTblName != _primaryTableName`).
4. Build JSON from the saved local state via `TblToJson(newID, tran)`, validate locally (`_Validate(OperationType.Save, postJson)`), and POST to `{ApiRoute}/Save/{sendId}`.
5. On the server (`NxDataController.SaveAsync`), check lock status and handle conflicts according to `ShouldBranchOnSave` and the controller's `AllowBranchOnSave` property:
   * **`AllowBranchOnSave == true` (default)**: When a conflict is detected on an existing record, do not overwrite existing data; switch to a new object, assign a new ID, and save as a new record (`DataBranched = true`, `NewID = realID`).
   * **`AllowBranchOnSave == false`**: When a conflict is detected, do not branch or write; return an error (`BadRequest` / `NxValidationErrorCode.LockedByOther`).
6. On the client, if the server response indicates failure (`!op.Success`), roll back the local transaction and return `op` as-is. If successful, determine branching from the API response (`conflictSaved = !isNewSave && op.DataBranched`), apply `ApplyWorkingToRaw` and `op.RawData` (updating detail parent IDs via `_UpdateDetailIDExec` when `newID` differs from `op.NewID`, calling `UpdateRawDataToTbl`, and rebuilding working memory), and commit the local transaction. On transport error, parse error, or exception, roll back the transaction.
7. After `PauseAsync()` is released, if the API response indicated conflict branching (`conflictSaved == true`), invoke `OnDataBranchedAsync(sendId)` (wired in `SyncBaseDataObjMgr` to `RestoreBranchedSourceAsync` -> `SyncOnDemandAsync`) to rebuild/restore the original ID (`sendId`) item from the server's canonical data.

### 2.4 Renaming (`ReNameAsync`)

1. Pause synchronization with `NxSyncControl.For(DBcon).PauseAsync()` and run rename validation (`OperationType.Rename`).
2. Call `{ApiRoute}/ReName/{DataID}/{newName}` so the server checks the lock and updates the database.
3. Apply `op.RawData` returned by the server to the local database and object via `UpdateRawDataToTbl`.

### 2.5 Deleting (`DeleteDataAsync`)

1. Pause synchronization with `NxSyncControl.For(DBcon).PauseAsync()` and POST the target IDs to `{ApiRoute}/Delete`.
2. On the server, validate, check locks, and delete each record, returning any IDs that could not be deleted in `FailedIds`.
3. If the server returns an error (`!op.Success`), skip local deletion and return the result as-is. Otherwise, delete only succeeded IDs not listed in `FailedIds` locally via `_DeleteDataObjFromListAsync`, appending any local deletion failures to `FailedIds`.

### 2.6 Lock Operations and Closing Edit (`SetLockAsync` / `SetUnLockAsync` / `DataCloseAsync`)

1. `SetLockAsync` and `SetUnLockAsync` call `{ApiRoute}/SetLockStatus` (`doLock = true / false`) and persist the returned `op.LockStatus` lock timestamp and user ID to the local database via `UpdateRawDataToTbl`.
2. `DataCloseAsync` calls `{ApiRoute}/SetLockStatus` (`doLock = false`) to release the server lock, and runs `_dataObj.DataCloseAsync()` plus `_UpdatePropertiesFromTblAsync()` only if release is confirmed (`op.Success && lockStatus != null && !lockStatus.IsLocked && !lockStatus.HasError`). If lock release fails, local close is not executed.

### 2.7 Synchronizing and Fetching Data (`LoadCatalog` / `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`)

1. **Catalog loading (`LoadCatalog`)**: Fetches lightweight preload metadata (such as PK, name, parent ID, and data type) from `{ApiRoute}/catalog`, instantiates objects via `CreateNewDataObj`, and adds them to the local list. Objects matching the manager's `DataType` (excluding distinct types such as folders) have their `DataType` set to `NxDataType.Catalog`. Check `DataType` in the UI/caller and call `SyncOnDemandAsync` to fetch full records before detail operations or copying (`SendDataAsync` performs individual sync internally when needed).
2. **Delta and query synchronization (`SyncData` / `SyncDataCore`)**: Parameterless `SyncData()` calls `SyncData(null)` and fetches changes since `Refreshed_at` from `{ApiRoute}/sync/{refreshed_at:O}`. Passing a `RecordQuery` treats `refreshed_at` as `DateTime.MinValue` and appends query parameters such as `pageIndex`, `pageSize`, and `ids`. Received `SyncItems` are applied to the local database in a transaction via `JsonToTblAsync`, followed by `SetParentAll()` and raising `DataChanged`. Records with `UpdatedAt == DateTime.MaxValue && LockedAt == DateTime.MinValue` are treated as deleted on the server and removed locally.
3. **Chunked and on-demand synchronization (`SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`)**: Use `SyncPageAsync` (single page) or `SyncAllChunksAsync` (all pages sequentially) for incremental/background sync. When specific IDs are needed immediately, call `SyncOnDemandAsync(targetIds)` to set `_onDemandRequested`, acquire a sync slot, and prioritize those IDs.

---

## 3. Return Values and Evaluation Rules

### 3.1 `NxOperationResult<TKey>`

Common result DTO returned by most synchronization operations.

* **Success (`Success`)**: `true` when both `ValidationErrorCode == NxValidationErrorCode.None` and `OperationErrorCode == NxOperationErrorCode.None`; otherwise `false` (inspect error codes and `LockStatus` in the caller)
* **Conflict branch flag (`DataBranched`)**: `true` when saving an existing record detected a conflict on the server and saved under a new ID (`NewID`) instead of overwriting
* **ID and timestamp (`NewID` / `UpdateAt`)**: Resolved ID and update timestamp returned from operations such as `SaveAsync`
* **Failed IDs (`FailedIds`)**: List of IDs that failed during operations such as delete
* **Lock state (`LockStatus`)**: Server-side lock state returned by lock operations, `DataOpenAsync`, `DataCloseAsync`, etc.
* **Payload and sync metadata (`RawData` / `SyncItems` / `RefreshedAt` / paging fields)**: Raw record data (`RawData`), JSON sync items (`SyncItems`), sync baseline timestamp (`RefreshedAt`), and paging info (`PageIndex`, `TotalCount`, `TotalPageCnt`)
* **Message (`Message`)**: Diagnostic or UI display message

### 3.2 `LockStatus`

Encapsulates server lock state and evaluation properties for the requesting user (`lockReqUsr`) with a default timeout of 10 minutes.

* `IsTimeValid`: Whether `Locked_at` is within the valid lock window
* `IsMine`: Whether `LockedByUserId` matches the current user (`lockReqUsr`)
* `CanEdit`: `true` unless locked for edit by another user (`!IsLockedForEdit`)
* `CanSave`: `true` if the record does not exist (`!Exists`) or holds a non-expired lock owned by the current user
* `Result`: `DbError`, `RecordNone`, `LockedByOther`, or `Success`

### 3.3 `NxChunkSyncResult<TKey>`

Return value for `SyncPageAsync` and `SyncAllChunksAsync`.

* `Success`: Whether the chunk sync step progressed without failure
* `Completed`: Whether all pages have been synchronized
* `InterruptedByOnDemand`: Whether chunk sync paused due to an on-demand sync request (`_onDemandRequested`)
* `NextPageIndex`: Page index to sync next
* `SyncedCount` / `TotalCount`: Count synced in this call and total count
* `RefreshedAt` / `Message`: Sync baseline timestamp and status message

### 3.4 Return Value Summary by Method

| Method (Mgr / Obj) | Return Type | Key Points to Check |
| --- | --- | --- |
| `DataOpenAsync()` | `Task<NxOperationResult<TKey>>` | Returns lock acquisition and latest record application results; do not enter edit mode if `Success == false` or editing is not permitted |
| `SaveAsync(workingRaw, subTables)` | `Task<NxOperationResult<TKey>>` | Returns local save + server sync results; rolls back locally if `Success == false`. When `Success == true` and `DataBranched == true`, it saved under `NewID` and triggers `OnDataBranchedAsync` to restore the original ID item, so update UI ID/display state accordingly |
| `ReNameAsync(newName)` | `Task<NxOperationResult<TKey>>` | Returns server lock check/rename and local update results; check `Success` and `RawData` |
| `SetLockAsync()` / `SetUnLockAsync()` | `Task<NxOperationResult<TKey>>` | Returns lock/unlock request results; check `OperationErrorCode` and `LockStatus` on failure |
| `DataCloseAsync()` | `Task<NxOperationResult<TKey>>` | Returns server unlock confirmation and local edit close results; skips local close if unlocking fails |
| `DeleteDataAsync(...)` | `Task<NxOperationResult<TKey>>` | Returns server delete and succeeded local delete results; skips local delete on API failure and lists partial failures in `FailedIds` |
| `LoadCatalog(query)` | `Task<NxOperationResult<TKey>>` | Returns catalog load results; loaded items (excluding other types) have `DataType == NxDataType.Catalog`, so check `DataType` before operations requiring full data |
| `SyncData()` / `SyncData(query)` | `Task<NxOperationResult<TKey>>` | Returns delta or query sync results; returns a skip message without calling the API if a sync slot cannot be acquired |
| `SyncOnDemandAsync(targetIds)` | `Task<NxOperationResult<TKey>>` | Returns priority sync results for target IDs; returns a normal `NxOperationResult<TKey>` without calling the API if no IDs are provided |
| `SyncPageAsync(...)` / `SyncAllChunksAsync(...)` | `Task<NxChunkSyncResult<TKey>>` | Returns single-page or full-pagination chunk sync progress; check `Completed`, `InterruptedByOnDemand`, and `NextPageIndex` |

---

## 4. Required Modules and Prerequisites (Server Sync and Lock Control)

Using `SyncBaseDataObj` and `SyncBaseDataObjMgr` for server synchronization and concurrency control requires the local CRUD core plus the following modules and prerequisites (server controller implementation details are covered separately in `Manual03`):

* **Sync core classes and scheduler**
  * `SyncBaseDataObj.cs` (`SyncBaseDataObj<TKey>`, `ISyncBaseDataObj<TKey>`)
  * `SyncBaseDataObjMgr.cs` (`SyncBaseDataObjMgr<TBase, TSync, TKey>`, `ISyncBaseDataObjMgr<TBase, TSync, TKey>`, `INotifyDataChanged`, `NxChunkSyncResult<TKey>`)
  * `SyncScheduler.cs` (`SyncScheduler<TKey>`): Interval scheduling and start/stop control delegating the sync callback
* **Local DB state, type mapping, and validation**
  * `InMemoryDatabaseState.cs` (`InMemoryDatabaseState`): SQLite in-memory initialization from schema JSON, foreign key enablement, master data seeding, and `NxTypeMapper.Set(...)` loading
  * `NxTypeMapper.cs` (`NxTypeMapper`, `NxTypeMap`, `NxTypeMapBuilder`): PostgreSQL-to-SQLite/C# type conversion and value coercion
  * `NxValidator.cs` (`NxValidator<TKey>`, `NxValidationErrorCode`, `NxValidationResult`): Validation for `Save`, `Delete`, `Rename`, `Sync`, `Import`, `LocalEdit`, etc.
* **Networking, lock state, DTOs, and endpoints**
  * `NetworkErrorHandler.cs` (`NxHttpClientFactory`, `NetworkErrorHandler`): `HttpClient` creation, simple GET retries, and mapping network outages to `503 ServiceUnavailable`
  * `LockState.cs` (`LockCommand<TKey>`, `LockResult`, `LockStatus`, `DataOpenResult`): Lock commands, state, expiration checks, and permission flags
  * `APIResponseDtos.cs` (`NxOperationErrorCode`, `SyncItem<TKey>`, `NxOperationResult<TKey>`): Shared DTOs for sync, CRUD, conflict branching, paging, and error codes
  * `ConvertedDBScms.cs` (`ForeignKeyInfo`, `ConvertedTableSchema`, `ConvertedColumnInfo`) and `NxDataType.cs` (`NxDataType`)
  * `CustomAuthStateProvider` and server endpoints under `ApiRoute` (`/catalog`, `/sync/{refreshed_at}`, `/Save/{id}`, `/DataOpenLatest`, `/SetLockStatus`, `/ReName/{id}/{newName}`, `/Delete`) as well as `/api/GetScm/data/{tableName}/{tenant_code}`, etc.
* **Concrete entities and managers**
  * Concrete `BaseDataObj<TKey>` / `BaseDataObjMgr<T, TKey>` decorated with `[NxObjsMetaData]`, paired with `SyncBaseDataObj<TKey>` / `SyncBaseDataObjMgr<TBase, TSync, TKey>` subclasses implementing `ApiRoute`
```