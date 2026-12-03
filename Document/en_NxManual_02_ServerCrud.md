# Overview of Sync Classes, Execution Flows, and Return Value Specifications

## 1. Overview

`SyncBaseDataObj` and `SyncBaseDataObjMgr` are CRUD classes that extend `BaseDataObj` and `BaseDataObjMgr` with **server data synchronization** and **concurrency/lock control**. Their basic usage mirrors `BaseDataObj` and `BaseDataObjMgr`, designed so you can work with them without feeling unnecessary differences in day-to-day handling.

However, because network communication and server-side lock control are involved, **additional outcomes and return types (`NxOperationResult`, `LockStatus`, `NxChunkSyncResult`, etc.) arise that do not occur in local-only operation—such as communication failures, lock (edit permission) acquisition failures, and write conflicts**. Clients and UI code must inspect these return values and implement appropriate follow-up handling (such as rollbacks, branched/new-record handling, failed-ID handling, and user notifications).

---

## 2. Concrete Synchronization Flows

### 2.1 Starting an Edit and Acquiring a Lock (`DataOpenAsync`)
1. Perform client-side local validation (`LocalEdit`) on the target item.
2. Call the server's `DataOpenLatest` endpoint to request a lock on the data.
3. The server checks lock availability and returns the latest data if editable (or returns a non-editable result if another user holds the lock).
4. The client applies the received latest data to the local DB, updates lock state, and transitions into an editable state.

### 2.2 Saving (`SaveAsync`)
1. Pause background/other sync operations (`NxSyncControl`) and start a local DB transaction.
2. Assign an ID for new records and save to the working table (and main table where applicable).
3. Serialize the target data to JSON and send it to the server's `Save` endpoint.
4. The server checks lock state; if an update or lock conflict by another user is detected, it avoids overwriting the existing record and assigns a new ID instead.
5. The server updates its DB and returns the resulting data, ID, and timestamp to the client.
6. The client applies the server response to the local DB and object and commits (or rolls back the local transaction on communication failure or server-side error).

### 2.3 Renaming (`ReNameAsync`)
1. Run client-side validation for the rename operation.
2. Call the server's `ReName` endpoint so the server verifies the lock and updates the DB.
3. Once the result is returned, apply the updated state to the client's local DB and object.

### 2.4 Deleting (`DeleteDataAsync` / `Delete`)
1. Send the list of target IDs to the server's `Delete` endpoint.
2. The server validates each item, acquires locks, and deletes within a transaction, returning any IDs that could not be deleted in `FailedIds`.
3. The client removes only the IDs that succeeded on the server from the local list/DB, and returns the remaining failed IDs and error details.

### 2.5 Ending an Edit and Releasing a Lock (`DataCloseAsync` / `SetLockAsync` / `SetUnLockAsync`)
1. Request lock release (or lock acquisition) from the client to the server.
2. The server updates lock state and returns the result.
3. Once lock release is confirmed, the client completes local edit-closing and state updates.

### 2.6 Data Synchronization and Retrieval (`LoadCatalog` / `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`)
1. **Catalog loading (`LoadCatalog`)**: Fetch minimal fields first to populate lists/trees and put the UI in a standby state. The objects created here are `BaseDataObj` instances (the data entity objects themselves), but until full synchronization completes, their `DataType` is set to `Catalog` (excluding separate types such as folders). Clients and UI code must check each object's `DataType`, and if performing operations or detail actions on `Catalog`-state items, run individual synchronization via the manager's on-demand sync (`SyncOnDemandAsync`) first.
2. **Delta / standard sync (`SyncData`)**: Fetch records updated or locked since the last sync timestamp from the server, apply them to the local DB and object list, and rebuild parent-child relationships.
3. **Chunked sync / on-demand sync (`SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync`)**: Synchronize large datasets incrementally page by page, and prioritize specific IDs via on-demand sync when needed immediately.

---

## 3. Return Values and Evaluation Rules

### 3.1 `NxOperationResult<TKey>`
The common result class returned by many synchronization methods.

* **Success evaluation (`Success`)**
  * Returns `true` when `ValidationErrorCode == NxValidationErrorCode.None` and `OperationErrorCode == NxOperationErrorCode.None`
  * Returns `false` if either error code is set, so callers should check result status, error codes, and/or `LockStatus`
* **Conflict branch flag (`DataBranched`)**
  * Set to `true` when a save conflict occurred and the record was saved under a new ID rather than overwriting existing data
* **ID and timestamp (`NewID` / `UpdateAt`)**
  * Holds the finalized ID and update timestamp returned from operations such as `SaveAsync` and `ReNameAsync`
* **Failed IDs (`FailedIds`)**
  * Holds target IDs that failed during a delete operation
* **Lock state (`LockStatus`)**
  * Holds the server-side lock state for operations such as lock acquire/release and `DataOpenAsync`
* **Payload and sync metadata (`RawData` / `SyncItems` / `RefreshedAt` / paging fields)**
  * Holds updated raw server data (`RawData`), JSON items from sync/latest-data calls (`SyncItems`), reference timestamp (`RefreshedAt`), and paging info (`PageIndex`, `TotalCount`, `TotalPageCnt`)
* **Message (`Message`)**
  * Holds human-readable messages for UI display or logging

### 3.2 `LockStatus`
Holds server-side lock information along with evaluation properties relative to the requesting user (`lockReqUsr`) (default lock timeout: 10 minutes).

* `IsTimeValid`: Whether the lock timestamp (`Locked_at`) is still within the timeout window
* `IsMine`: Whether the current lock holder (`LockedByUserId`) matches the requesting user (`lockReqUsr`)
* `CanEdit`: `true` if not locked by another user (`!IsLockedForEdit`)
* `CanSave`: `true` if the record does not exist (`!Exists`) or holds a valid lock owned by the current user
* `Result`: Returns one of `DbError`, `RecordNone`, `LockedByOther`, or `Success`

### 3.3 `NxChunkSyncResult<TKey>`
The return type for `SyncPageAsync` and `SyncAllChunksAsync`.

* `Success`: Whether the chunk sync step succeeded
* `Completed`: Whether all pages (the final page) have been synced
* `InterruptedByOnDemand`: Whether execution yielded early due to an on-demand sync request (`_onDemandRequested`)
* `NextPageIndex`: The next page index to synchronize
* `SyncedCount` / `TotalCount`: Number of items synced in the step and total item count
* `RefreshedAt` / `Message`: Sync reference timestamp and status message

### 3.4 Method Return Value Reference

| Method (Mgr / Obj) | Return Type | What to Check |
| :--- | :--- | :--- |
| `DataOpenAsync()` | `Task<NxOperationResult<TKey>>` | Result of lock acquisition and latest-data load when starting an edit. Do not enter edit mode if `Success == false` or editing is disallowed (e.g., locked by another user). |
| `SaveAsync(...)` | `Task<NxOperationResult<TKey>>` | Result of local save plus server sync. Local changes roll back if `Success == false`. If `Success == true` and `DataBranched == true`, the item was saved under a new ID (`NewID`) due to conflict, so update UI IDs/state accordingly. |
| `ReNameAsync(newName)` | `Task<NxOperationResult<TKey>>` | Result of server-side lock check, rename, and local reflection. Check `Success`, `RawData`, and `UpdateAt`. |
| `SetLockAsync()` / `SetUnLockAsync()` | `Task<NxOperationResult<TKey>>` | Result of lock acquire/release request. Check `OperationErrorCode` and `LockStatus` on communication or server errors. |
| `DataCloseAsync()` | `Task<NxOperationResult<TKey>>` | Result of confirming server lock release and closing local edit state. Do not finalize local close if lock release fails. |
| `DeleteDataAsync(...)` | `Task<NxOperationResult<TKey>>` | Result of server deletion and local removal of succeeded items. `Success == false` on full API failure; `FailedIds` contains IDs that failed. |
| `LoadCatalog(query)` | `Task<NxOperationResult<TKey>>` | Result of loading lightweight catalog metadata into the list. Loaded items have `DataType == NxDataType.Catalog`, so check `DataType` before operations requiring full data. |
| `SyncData()` / `SyncData(query)` | `Task<NxOperationResult<TKey>>` | Result of delta or query-filtered sync. Returns a `Message` without making network calls if skipped due to an active operation. |
| `SyncOnDemandAsync(targetIds)` | `Task<NxOperationResult<TKey>>` | Result of priority sync for the specified IDs. Returns a normal `NxOperationResult<TKey>` if the ID list is empty. |
| `SyncPageAsync(...)` / `SyncAllChunksAsync(...)` | `Task<NxChunkSyncResult<TKey>>` | Progress result for single-page or full chunked sync. Inspect `Completed`, `InterruptedByOnDemand`, and `NextPageIndex` to manage continuation or interruption. |
