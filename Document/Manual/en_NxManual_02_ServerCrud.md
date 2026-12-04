# Overview, Processing Flow, and Return Value Specifications for Sync Classes

## 1. Overview

`SyncBaseDataObj<TKey>` and `SyncBaseDataObjMgr<TBase, TSync, TKey>` are synchronization classes that wrap `BaseDataObj<TKey>` and `BaseDataObjMgr<T, TKey>` (which handle local CRUD) to add **server data synchronization** and **exclusive concurrency control (locking)**[cite: 8, 9]. From the UI or caller side, they are accessed primarily through interfaces (`ISyncBaseDataObj<TKey>` / `IBaseDataObj<TKey>` and `ISyncBaseDataObjMgr<TBase, TSync, TKey>` / `IBaseDataObjMgr<TBase, TKey>`) and are designed so you can operate them with minimal awareness of differences from local CRUD[cite: 8, 9].

However, because network communication and server-side locking are involved, **additional outcomes and return types (`NxOperationResult<TKey>`, `LockStatus`, `NxChunkSyncResult<TKey>`, etc.) occur that do not exist in purely local execution, such as communication errors, lock acquisition failures, and edit conflicts**[cite: 7, 8, 9]. Since `SyncBaseDataObj` and `SyncBaseDataObjMgr` handle database rollbacks and local state updates internally, the client and UI layers should inspect these return values and focus on **managing UI state and subsequent screen control (such as tracking updated IDs and display state when a conflict branches data, reflecting failed deletion IDs and clearing selections on screen, and notifying or prompting the user to retry)**[cite: 7, 8, 9].

In addition, during initial loading (`InitializeAsync`) and update, save, delete, or lock operations, `NxSyncControl` pauses background synchronization or coordinates sync slots[cite: 8, 9]. Inside `DataChanged` event handlers, awaiting any operation that calls `PauseAsync()` (such as saving or deleting) will cause a deadlock, so keep event handlers limited to lightweight tasks such as UI re-rendering[cite: 8].

---

## 2. Synchronization Processing Flow

### 2.1 Loading Lists and Initial Data (`InitializeAsync`)
1. Pauses synchronization via `NxSyncControl.For(DBcon).PauseAsync()`[cite: 8].
2. Calls `_baseDataObjMgr.InitializeAsync(q)` internally to load records from the local database[cite: 8].
3. Replaces the loaded `TBase` instances with a list wrapped in `TSync` objects and establishes parent-child relationships via `SetParentAll()`[cite: 8].

### 2.2 Starting Edit and Acquiring a Lock (`DataOpenAsync`)
1. Pauses synchronization via `NxSyncControl.For(DBcon).PauseAsync()` and runs local validation (`OperationType.LocalEdit`) on the client[cite: 9].
2. Sends `DataID` to the server's `{ApiRoute}/DataOpenLatest` endpoint to request a lock and the latest record data[cite: 9].
3. The server checks lock availability and returns the latest data (`SyncItems`) along with `LockStatus` if editable (or `Success == false` / a non-editable status if another user holds the lock or an error occurs)[cite: 9].
4. The client writes the received latest data (the first element of `SyncItems`) into the local database inside a transaction via `JsonToTblAsync`, updates lock metadata, and executes `_dataObj._UpdatePropertiesFromTblAsync()` followed by `_dataObj.DataOpenAsync()`[cite: 9].

### 2.3 Saving (`SaveAsync`)
1. Pauses synchronization via `NxSyncControl.For(DBcon).PauseAsync()` and begins a local database transaction[cite: 9].
2. For new records, assigns a provisional ID locally (`EnsureIDForSave`) and populates the target ID column in both `workingRaw` and `subTables`[cite: 9].
3. Executes local operations first: cleaning up working detail records (`_SyncAndDeleteWorkingDetailsAsync`), saving to the working tables (`SaveWorkingAsync`), and—when separate working tables are configured (`W_primaryTblName != _primaryTableName`)—propagating changes to the main tables (`SaveQueryExec`)[cite: 9].
4. Generates JSON from the locally saved state using `TblToJson(newID, tran)` and posts it to `{ApiRoute}/Save/{SendID}`[cite: 9].
5. The server checks the lock state; if an update or lock conflict by another user is detected, it saves the payload under a newly generated ID (`NewID`) instead of overwriting the existing record[cite: 7, 9].
6. If the server responds with success, the client applies `ApplyWorkingToRaw` and `op.RawData` (`_UpdateDetailIDExec`, `UpdateRawDataToTbl`, and rebuilding working memory) and commits the local transaction. If a communication failure, parse error, or server-side error occurs, the local transaction is rolled back[cite: 9].

### 2.4 Renaming (`ReNameAsync`)
1. Pauses synchronization via `NxSyncControl.For(DBcon).PauseAsync()` and validates the rename operation (`OperationType.Rename`)[cite: 9].
2. Calls `{ApiRoute}/ReName/{DataID}/{newName}` so the server verifies the lock and updates the database[cite: 9].
3. Applies `op.RawData` returned by the server to the local database and entity via `UpdateRawDataToTbl`[cite: 9].

### 2.5 Deleting (`DeleteDataAsync`)
1. Pauses synchronization via `NxSyncControl.For(DBcon).PauseAsync()` and sends the list of target IDs to `{ApiRoute}/Delete`[cite: 8].
2. The server validates each item, verifies locks, performs deletions, and returns any IDs that could not be deleted in `FailedIds`[cite: 7, 8].
3. If the server reports an error (`!op.Success`), no local deletion is performed and the result is returned directly[cite: 8]. Otherwise, only IDs not present in `FailedIds` are deleted locally (`_DeleteDataObjFromListAsync`), and any IDs that fail local deletion are also appended to `FailedIds` before returning[cite: 8].

### 2.6 Lock Operations and Ending Edit (`SetLockAsync` / `SetUnLockAsync` / `DataCloseAsync`)
1. `SetLockAsync` and `SetUnLockAsync` call `{ApiRoute}/SetLockStatus` (`doLock = true / false`) and persist the returned `op.LockStatus` timestamp and locking user ID to the local database via `UpdateRawDataToTbl`[cite: 9].
2. `DataCloseAsync` requests lock release from the server via `{ApiRoute}/SetLockStatus` (`doLock = false`), and executes `_dataObj.DataCloseAsync()` and `_UpdatePropertiesFromTblAsync()` only after release is confirmed (`op.Success` and `lockStatus != null && !lockStatus.IsLocked && !lockStatus.HasError`)[cite: 9]. If lock release fails, local close processing is not executed[cite: 7, 9].

### 2.7 Data Synchronization and Retrieval (`LoadCatalog` / `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`)
1. **Catalog Retrieval (`LoadCatalog`)**: Fetches minimal metadata required for list or tree display from `{ApiRoute}/catalog`, instantiates objects, and adds them to the local list[cite: 8]. Objects whose `DataType` matches the manager's default `DataType` (excluding folders or other distinct types) have their `DataType` set to `NxDataType.Catalog`[cite: 8]. The UI or caller should inspect `DataType`; when performing detailed operations or copy actions on `Catalog` items (note that `SendDataAsync` triggers an individual sync internally), fetch the full record beforehand via `SyncOnDemandAsync` as needed[cite: 8, 9].
2. **Differential and Conditional Sync (`SyncData` / `SyncDataCore`)**: Parameterless `SyncData()` delegates to `SyncData(null)`, fetching changes since the previous `Refreshed_at` timestamp from `{ApiRoute}/sync/{refreshed_at:O}`[cite: 8]. When a `RecordQuery` is supplied, `refreshed_at` is treated as `DateTime.MinValue` and `pageIndex`, `pageSize`, and `ids` are appended as query parameters[cite: 8]. Returned `SyncItems` are written to the local database inside a transaction via `JsonToTblAsync`, parent-child links are rebuilt with `SetParentAll()`, and `DataChanged` is raised[cite: 8]. Records with `UpdatedAt == DateTime.MaxValue && LockedAt == DateTime.MinValue` are treated as deleted on the server and removed locally[cite: 8].
3. **Chunked and On-Demand Sync (`SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`)**: For large datasets, data can be synchronized incrementally one page at a time via `SyncPageAsync` or sequentially across all pages via `SyncAllChunksAsync`[cite: 8]. When specific IDs are needed immediately, calling `SyncOnDemandAsync(targetIds)` sets the interrupt flag (`_onDemandRequested`), acquires a sync slot, and prioritizes syncing those IDs[cite: 8].

---

## 3. Return Values and Evaluation Logic

### 3.1 `NxOperationResult<TKey>`
A shared result class returned by most synchronization and CRUD methods[cite: 7, 8, 9].

- **Success Determination (`Success`)**
  - Evaluates to `true` when both `ValidationErrorCode == NxValidationErrorCode.None` and `OperationErrorCode == NxOperationErrorCode.None`
  - Evaluates to `false` if either error code is set; callers should inspect the error codes and `LockStatus` accordingly[cite: 7]
- **Conflict Branch Flag (`DataBranched`)**
  - Set to `true` when saving an existing record encounters a server-side conflict and is saved as a new record under a separate ID instead of overwriting[cite: 7, 9]
- **ID and Update Timestamp (`NewID` / `UpdateAt`)**
  - Stores the finalized record ID and update timestamp returned from operations such as `SaveAsync`[cite: 7, 9]
- **Failed Deletion IDs (`FailedIds`)**
  - Holds the list of target IDs that failed during deletion[cite: 7, 8]
- **Lock State (`LockStatus`)**
  - Contains server-side lock status returned during lock acquisition/release or `DataOpenAsync` / `DataCloseAsync`[cite: 7, 9]
- **Payload and Sync Metadata (`RawData` / `SyncItems` / `RefreshedAt` / Paging Info)**
  - Holds the updated authoritative record dictionary (`RawData`), JSON items returned by sync or latest-data calls (`SyncItems`), the reference timestamp (`RefreshedAt`), and paging fields (`PageIndex`, `TotalCount`, `TotalPageCnt`)[cite: 7, 8, 9]
- **Message (`Message`)**
  - Holds a message string for UI display or logging[cite: 7, 8, 9]

### 3.2 `LockStatus`
Encapsulates server-side lock state along with computed properties evaluated against the requesting user (`lockReqUsr`; default timeout is 10 minutes)[cite: 7].

- `IsTimeValid`: Whether the lock timestamp (`Locked_at`) is still within the timeout window
- `IsMine`: Whether the lock holder (`LockedByUserId`) matches the requesting user (`lockReqUsr`)
- `CanEdit`: `true` if not locked by another user (`!IsLockedForEdit`)
- `CanSave`: `true` if the record does not yet exist (`!Exists`) or is validly locked by the current user
- `Result`: Returns one of `DbError`, `RecordNone`, `LockedByOther`, or `Success`[cite: 7]

### 3.3 `NxChunkSyncResult<TKey>`
Returned by `SyncPageAsync` and `SyncAllChunksAsync`[cite: 7, 8].

- `Success`: Whether the chunk sync step/run succeeded
- `Completed`: Whether all pages have finished syncing
- `InterruptedByOnDemand`: Whether execution paused due to an on-demand sync interrupt (`_onDemandRequested`)
- `NextPageIndex`: The next page index to synchronize
- `SyncedCount` / `TotalCount`: Number of items synced in this run and total item count
- `RefreshedAt` / `Message`: Reference sync timestamp and status message[cite: 7, 8]

### 3.4 Return Value Summary by Method

| Method (`Mgr` / `Obj`) | Return Type | Key Points to Check |
| :--- | :--- | :--- |
| `DataOpenAsync()` | `Task<NxOperationResult<TKey>>` | Returns the result of acquiring a lock and applying the latest server data before editing. Prevent entering edit mode if `Success == false` or editing is disallowed (e.g., locked by another user)[cite: 7, 9] |
| `SaveAsync(...)` | `Task<NxOperationResult<TKey>>` | Returns the result of local save plus server persistence. Local changes are rolled back automatically when `Success == false`. When `Success == true` and `DataBranched == true`, the record was saved under a new ID (`NewID`), so the UI must update its tracked ID and display state[cite: 7, 9] |
| `ReNameAsync(newName)` | `Task<NxOperationResult<TKey>>` | Returns the result of server-side lock verification, rename update, and local sync. Check `Success` and `RawData`[cite: 7, 9] |
| `SetLockAsync()` / `SetUnLockAsync()` | `Task<NxOperationResult<TKey>>` | Returns the result of lock or unlock requests. Check `OperationErrorCode` and `LockStatus` on communication or server errors[cite: 7, 9] |
| `DataCloseAsync()` | `Task<NxOperationResult<TKey>>` | Returns the result of server-side lock release and local edit cleanup. Local close processing is skipped if lock release fails[cite: 7, 9] |
| `DeleteDataAsync(...)` | `Task<NxOperationResult<TKey>>` | Returns server deletion results and local removal for succeeded IDs. No local deletions run if the API call fails; on partial failure, failed IDs remain in `FailedIds`[cite: 7, 8] |
| `LoadCatalog(query)` | `Task<NxOperationResult<TKey>>` | Returns the result of loading catalog metadata into the list. Loaded items (excluding distinct types like folders) have `DataType == NxDataType.Catalog`; inspect `DataType` to decide whether on-demand sync is needed before detailed actions[cite: 7, 8] |
| `SyncData()` / `SyncData(query)` | `Task<NxOperationResult<TKey>>` | Returns the result of differential or filtered sync. If a sync slot cannot be acquired due to concurrent operations, no HTTP call is made and a skip message is returned[cite: 7, 8] |
| `SyncOnDemandAsync(targetIds)` | `Task<NxOperationResult<TKey>>` | Returns the priority sync result for the specified IDs. If `targetIds` is empty, returns a normal `NxOperationResult<TKey>` without making an HTTP call[cite: 7, 8] |
| `SyncPageAsync(...)` / `SyncAllChunksAsync(...)` | `Task<NxChunkSyncResult<TKey>>` | Returns progress for single-page or full chunked synchronization. Inspect `Completed`, `InterruptedByOnDemand`, and `NextPageIndex` to determine continuation, interruption, or completion[cite: 7, 8] |

---

## 4. Required Modules and Prerequisites (Server Sync & Concurrency Control)

Using `SyncBaseDataObj` and `SyncBaseDataObjMgr` for server synchronization and exclusive locking requires the following modules and components in addition to the local CRUD core (server-side API controller implementation and specifications are covered separately in `Manual03`):

- **Synchronization Base Classes and Scheduler**
  - `SyncBaseDataObj.cs` (`SyncBaseDataObj<TKey>`, `ISyncBaseDataObj<TKey>`)
  - `SyncBaseDataObjMgr.cs` (`SyncBaseDataObjMgr<TBase, TSync, TKey>`, `ISyncBaseDataObjMgr<TBase, TSync, TKey>`, `INotifyDataChanged`, `NxChunkSyncResult<TKey>`)
  - `SyncScheduler.cs` (`SyncScheduler<TKey>`): Controls periodic sync intervals, startup, and shutdown while delegating the sync operation itself
- **Local Database State, Type Mapping, and Validation Infrastructure**
  - `InMemoryDatabaseState.cs` (`InMemoryDatabaseState`): Initializes the SQLite in-memory database from schema JSON, enables foreign keys, loads master tables, and registers the canonical type map via `NxTypeMapper.Set(...)`
  - `NxTypeMapper.cs` (`NxTypeMapper`, `NxTypeMap`, `NxTypeMapBuilder`): Converts PostgreSQL column types to SQLite and C# types and coerces values consistently across layers
  - `NxValidator.cs` (`NxValidator<TKey>`, `NxValidationErrorCode`, `NxValidationResult`): Validation infrastructure for `Save`, `Delete`, `Rename`, `Sync`, `Import`, and `LocalEdit`
- **HTTP Communication, Locking, Response DTOs, and API Endpoints**
  - `NetworkErrorHandler.cs` (`NxHttpClientFactory`, `NetworkErrorHandler`): Creates `HttpClient` instances with single-retry handling for `GET` requests and converts network failures into `503 ServiceUnavailable`
  - `LockState.cs` (`LockCommand<TKey>`, `LockResult`, `LockStatus`, `DataOpenResult`): Lock request DTOs and lock state/expiration evaluation properties
  - `APIResponseDtos.cs` (`NxOperationErrorCode`, `SyncItem<TKey>`, `NxOperationResult<TKey>`): Shared DTOs for sync, CRUD, conflict branching, paging, and error codes
  - `ConvertedDBScms.cs` (`ForeignKeyInfo`, `ConvertedTableSchema`, `ConvertedColumnInfo`) and `NxDataType.cs` (`NxDataType`)
  - `CustomAuthStateProvider` (authentication state/user lookup) and server endpoints under `ApiRoute` (`/catalog`, `/sync/{refreshed_at}`, `/Save/{id}`, `/DataOpenLatest`, `/SetLockStatus`, `/ReName/{id}/{newName}`, `/Delete`, plus `/api/GetScm/data/{tableName}/{tenant_code}`, etc.)
- **Concrete Entity and Manager Implementations**
  - Concrete `BaseDataObj<TKey>` and `BaseDataObjMgr<T, TKey>` classes decorated with `[NxObjsMetaData]`, paired with derived `SyncBaseDataObj<TKey>` and `SyncBaseDataObjMgr<TBase, TSync, TKey>` classes (requiring `ApiRoute` implementation)[cite: 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18]