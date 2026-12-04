```markdown
# Nx Architecture Server Controller Specification (NxDataController)

## 1. Overview and Design Policy

`NxDataController<T, TKey>` is a base abstract controller that provides common server-side infrastructure for data CRUD, lock control, and synchronization data delivery.

* **Symmetry with Client Sync Wrappers**
  * Just like the client-side Sync wrappers, it executes operations using `BaseDataObj<TKey>` and server-side managers (`IsrvBaseDataObjMgr<T, TKey>`)
* **Entity-Agnostic Common Pipeline**
  * Because all endpoints operate based on metadata attributes (`NxObjsMetaDataAttribute`), every entity performs server-side CRUD under the same structure, validation, locking, and transaction control
* **Localized Extension via Hooks**
  * Concrete controllers do not need to implement basic CRUD logic. You only override `protected virtual` hooks when entity-specific business requirements exist
* **Enforcement of Authentication and Tenant Boundaries, and Handling of Authentication Infrastructure**
  * `[Authorize]` is applied across the controller, and tenant context (`_tenantCode`) and user context (`_userID`) resolved per request are enforced across data rows
  * For evaluation, testing, or standard setups, you can use the standard authentication infrastructure provided by `NxRebuild` as is. When integrating into an enterprise system, use the enterprise's own authentication infrastructure and adapt the authentication resolution point on the abstract class (`NxDataController`)—where `_tenantCode` and `_userID` are resolved and set—so `tenant_code` and `user_id` can be retrieved from it

---

## 2. Common Initialization Pipeline (`CreateObjMgrAsync`)

Each endpoint calls `CreateObjMgrAsync(RecordQuery query)` before executing core logic to build the per-request execution context.

1. **Resolve User and Tenant Information (`SetUserInfo` / Auth Resolution Point)**: Retrieves the logged-in `user_id` and `tenant_code`—from the standard `NxRebuild` authentication infrastructure during evaluation/standard setups, or from the adapted resolution point when integrated into an enterprise system—and sets `_userID` and `_tenantCode` so both the controller and the server-side manager (via `CreateMgrInstance`) can reference them
2. **Ensure Database Connection (`EnsureConnection`)**: Opens a request-scoped `NpgsqlConnection` and registers it with `HttpContext.Response.RegisterForDispose` so it is disposed (returned to the pool) when the response ends
3. **Initialize Schema and Type Mapper (`InitializeNxApi`)**: Retrieves the latest schema from `NxSchemaCache` and sets the `NxTypeMapper` reference
4. **Instantiate and Initialize Manager**: Creates an `IsrvBaseDataObjMgr<T, TKey>` via `CreateMgrInstance(uid)` implemented by the concrete class, and loads target data via `InitializeAsync(query)`

---

## 3. Mapping Between Sync Wrapper Methods and API Endpoints

Client-side Sync wrapper methods correspond functionally to `NxDataController` endpoints as follows:

| Client Sync Wrapper | Server API Endpoint | Primary Role |
| :--- | :--- | :--- |
| `LoadCatalog`, etc. | `GET catalog` | Retrieves lightweight catalog data for list and tree display |
| `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync` | `GET sync/{refreshedAt}` | Synchronizes authoritative JSON via delta sync, filtered queries, paging, or target IDs |
| `DataOpenAsync` | `POST DataOpenLatest` | Acquires an edit lock and retrieves the latest authoritative JSON |
| `SaveAsync` | `POST Save/{dataId}` | Performs validation, conflict detection/branching ID allocation, DB save, lock retention, and result return |
| `ReNameAsync` | `POST ReName/{dataId}/{newName}` | Performs rename validation, lock check, DB update, lock release, and result return |
| `DeleteDataAsync` | `POST Delete` | Performs per-ID validation, locking, and transactional deletion across multiple IDs |
| `SetLockAsync` / `SetUnLockAsync` / `DataCloseAsync` | `POST SetLockStatus` | Explicitly acquires or releases locks

---

## 4. Detailed Endpoint Specifications

### 4.1 Catalog Retrieval: `GET catalog`
Returns only minimal metadata columns lightweightly so the client can build data lists or hierarchies before full synchronization completes.

* **Query Construction**: Converts `RecordQuery` and comma-separated `ids` (when provided) into `q.TargetIds` and runs `CreateObjMgrAsync(q)`
* **Returned Columns**: Primary key columns (`_priTblPkColList`), parent ID (`_parentIdCol`), data name (`_nameColName`), data type (`_dataTypeCol`), locked timestamp (`_lockedAtCol`), and updated timestamp (`_updateAtCol`)
* **Extension Point**: Override `AddCatalogColumns(obj, row)` to append entity-specific columns to catalog rows

### 4.2 Synchronization and Delta Retrieval: `GET sync/{refreshedAt}`
Handles delta sync, filtered sync, paged sync, and target-ID sync in one place.

* **Automatic Delta Condition**: When custom query filters (`And` / `Or` / `TargetIds` / `Keyword`) are empty and `refreshedAt > DateTime.MinValue`, automatically adds `_updateAtCol >= refreshedAt` or `_lockedAtCol >= refreshedAt` as an `Or` condition
* **JSON Serialization**: Serializes each matching object with `obj.TblToJson()` and stores `SyncItem<TKey>` entries (`DataId` and `Data`)
* **Return Value (`NxOperationResult<TKey>`)**
  * `SyncItems`: Target items to synchronize
  * `RefreshedAt`: `DateTime.UtcNow.AddSeconds(-10)` (reference timestamp with a margin to absorb network latency and clock skew)
  * `PageIndex` / `TotalCount` / `TotalPageCnt`: Paging metadata

### 4.3 Begin Edit and Acquire Lock: `POST DataOpenLatest`
Corresponds to client `DataOpenAsync` to acquire an edit lock and fetch the latest data.

1. Initializes the manager for the target `dataId` and calls `DataObj._SetLockAsync()`
2. **Record Does Not Exist (`!lockst.Exists`)**: Returns `LockStatus` treating the record as new (`RawData = null`)
3. **Not Editable (`!lockst.CanEdit || lockst.Result != LockResult.Success`)**: For business/lock failures such as another user holding the lock, returns `Ok` with `ValidationErrorCode = LockedByOther` and `LockStatus` (without returning the JSON payload)
4. **Editable**: Retrieves authoritative JSON via `dataObj.TblToJson(dataId, null)` and returns `SyncItems` (1 item) along with `LockStatus`

### 4.4 Save: `POST Save/{dataId}`
Corresponds to client `SaveAsync` to handle validation, conflict branching, DB persistence, lock retention, and returning updated properties end-to-end.

1. **Validation**: Calls `obj._Validate(OperationType.Save, ReceiveJson)` on the existing or newly created object; returns `BadRequest` on failure
2. **Lock Check and Conflict Branching**
   * Calls `obj._SetLockAsync()`
   * If `!lockst.CanSave` (update or lock conflict by another user), treats it as `conflictDetected = true` rather than discarding with an error
   * For new records or when `conflictDetected == true`, allocates a new ID via `EnsureIDForSave(obj, tran)` and updates the ID on the parent row and all child table rows so it is saved as separate data
3. **Tenant Code Enforcement**: Overwrites `_tenantCodeCol` across all tables and rows in the incoming payload with `_tenantCode` resolved from authentication
4. **Write Order Inside Transaction**
   1. `obj._DeleteDetailQueryExecAsync(tran)` (deletes existing detail rows)
   2. `BeforeSaveProcess(obj, workingRaw, tran)` (pre-save hook, `Task<NxOperationResult<TKey>>`)
   3. Sets `_updateAtCol` on the parent row to `DateTime.UtcNow` and writes to the DB via `obj.JsonToTblAsync(SaveJson, tran)`
   4. `obj._ReWriteLockInfoAsync(tran, null, null)` (re-applies/extends lock metadata in DB after JSON write)
   5. `AfterSaveProcess(obj, workingRaw, tran)` (post-save hook, `Task<NxOperationResult<TKey>>`)
5. **Commit and Return Result**: After `tran.Commit()`, refreshes in-memory properties from DB via `obj._UpdatePropertiesFromTblAsync()` and returns an `NxOperationResult<TKey>` containing `RawData`, `NewID`, `UpdateAt`, and `DataBranched`

### 4.5 Rename: `POST ReName/{dataId}/{newName}`
Renames a single item and releases its lock upon completion.

1. Validates the rename via `dataObj._Validate(OperationType.Rename, newName)`
2. Acquires a lock via `dataObj._SetLockAsync()` and verifies `HasError`, `!IsTimeValid`, and `!IsMine`
3. Updates the name in the DB via `dataObj.ReNameAsync(newName)`
4. Releases the lock via `await dataObj._SetUnLockAsync()` regardless of success or failure
5. On success, calls `await dataObj._UpdatePropertiesFromTblAsync()` and returns an `NxOperationResult<TKey>` with `RawData` and `UpdateAt`

### 4.6 Delete: `POST Delete`
Accepts `List<TKey> dataLst` and query parameter `softDelete` (default `false`), executing deletion independently per ID.

* **Per-Item Processing and Partial Success**: For each `dataId`, performs existence check, `_Validate(OperationType.Delete)`, edit-lock check via `_SetLockAsync()`, and transactional deletion
* **Execution Order Inside Transaction (`DeleteInTranAsync`)**
  1. `BeforeDeleteProcess(dataObj, tran)`
  2. `_dataObjMgr.DeleteDataAsync(new List<TKey> { dataObj.DataID }, softDelete, tran)`
  3. `AfterDeleteProcess(dataId, tran)`
* **Rollback and Lock Cleanup on Failure**: If an individual item fails validation, cannot be locked, fails deletion, or throws an exception, records that ID in `FailedIds` (attempting `_SetUnLockAsync()` if a lock was acquired) and continues processing remaining IDs. Sets `firstFailure` error codes on the returned `NxOperationResult<TKey>` only when all items fail

### 4.7 Lock Status Control: `POST SetLockStatus`
Accepts `LockCommand<TKey>` (`DataId`, `doLock`) and performs explicit lock control.

* Calls `dataObj._SetLockAsync()` when `doLock == true`, or `dataObj._SetUnLockAsync()` when `false`
* Returns `LockStatus` wrapped in `NxOperationResult<TKey>` (setting `OperationErrorCode = ServerException` when `lockStatus.HasError` is `true`)

---

## 5. Extension Hooks for Derived Controllers

Override the following `virtual` / `abstract` methods in a concrete controller when custom business logic, ID generation, or extra catalog columns are needed:

| Method Name | When Invoked | Primary Purpose |
| :--- | :--- | :--- |
| `CreateMgrInstance(Guid userId)` | Inside `CreateObjMgrAsync` (must implement) | Instantiates the entity's server-side manager (passing `_tenantCode` as well when needed) |
| `AddCatalogColumns(obj, row)` | When building each catalog row | Adds custom column values to catalog rows |
| `EnsureIDForSave(obj, tran)` | On new record save or conflict branch in `SaveAsync` | Implements custom ID generation (e.g., sequence/numbering tables) |
| `BeforeSaveProcess(obj, workingRaw, tran)` | In `SaveAsync` right before `JsonToTblAsync` | Runs pre-save business checks or transforms `workingRaw` (rolls back on failure) |
| `AfterSaveProcess(obj, workingRaw, tran)` | In `SaveAsync` right after lock rewrite and before commit | Runs same-transaction updates such as related tables, audit history, or aggregations |
| `BeforeDeleteProcess(obj, tran)` | In `DeleteInTranAsync` right before deletion | Runs extra delete checks or pre-delete cleanup (rolls back on failure) |
| `AfterDeleteProcess(DataID, tran)` | In `DeleteInTranAsync` right after deletion and before commit | Runs same-transaction post-delete cleanup or logging

---

## 6. Required Modules and Prerequisites (Server Controller Side)

To build server-side CRUD, sync delivery, and concurrency control using `NxDataController<T, TKey>`, the following modules and prerequisites are required:

* **Controller, Schema Cache, and Database Schema Provider**
  * `NxDataController.cs` (`NxDataController<T, TKey>`): Common pipeline and endpoints for catalog, sync, locking, save, rename, and delete
  * `NxSchemaCache.cs` (`NxSchemaCache`): Process-wide caching of `NxTypeMap` (`GetAsync` / `Invalidate`)
  * `DBSchemaProvider.cs` (`IDatabaseSchemaProvider`, `DatabaseSchemaProvider`): Reads table, column, primary key, and foreign key metadata from PostgreSQL `information_schema` and converts it into `ConvertedTableSchema`
* **Authentication Infrastructure and `tenant_code` / `user_id` Resolution**
  * For evaluation, testing, or standard setups, you can use the standard `NxRebuild` authentication infrastructure as is. When integrating into an enterprise system, use the enterprise's authentication infrastructure and adapt the resolution logic on the abstract class (`NxDataController`) so `tenant_code` (`Guid`) and `user_id` (`Guid`) can be retrieved from it
  * Ensure both the controller and the server-side manager can consistently reference `_tenantCode` and `_userID`
* **Shared Types, Entities, and Server Manager Implementations**
  * `BaseDataObj<TKey>` subclasses with `[NxObjsMetaData]`, `NxValidator<TKey>`, `NxTypeMapper`, `NxOperationResult<TKey>`, `LockState`, `NxDataType`, and `RecordQuery` / `Condition` in `NxRebuild.shared`
  * Server-side manager implementations (`IsrvBaseDataObjMgr<T, TKey>`), along with `Npgsql`, `Dapper`, and connection string configuration (`DefaultConnection`)

---

## 7. End-to-End Server CRUD Setup Flow (Adding a New Entity)

Assuming PostgreSQL already has the tables, primary keys, foreign keys, and management columns such as `tenant_code`, follow these standard steps to bring up server-side CRUD for a new entity:

### 7.1 Required Files and Responsibilities

| Layer / Placement | File / Class Type | Primary Responsibility |
| :--- | :--- | :--- |
| `NxRebuild.shared` (Entity) | `BaseDataObj<TKey>` subclass | Defines the entity and applies `[NxObjsMetaData(...)]` |
| `NxRebuild.shared` (Validation, optional) | `NxValidator<TKey>` subclass | Implements entity-specific save, delete, and rename validation rules |
| Auth Infrastructure (Standard or Enterprise) | Auth provider / user context resolver | Authenticates requests and provides/resolves `tenant_code` and `user_id` |
| `NxRebuild.Api` (Shared Infra) | `DatabaseSchemaProvider` / `NxSchemaCache` | Reads PostgreSQL schema and caches `NxTypeMap` |
| `NxRebuild.Api` (Server Mgr) | `IsrvBaseDataObjMgr<T, TKey>` implementation | Executes filtered loading using `tenant_code` / `user_id`, ID allocation, and deletion |
| `NxRebuild.Api` (Controller) | `NxDataController<T, TKey>` subclass | Defines API route, implements `CreateMgrInstance`, and overrides needed hooks

### 7.2 Defining Metadata (`NxObjsMetaDataAttribute`)
`NxDataController<T, TKey>` and `NxValidator<TKey>` read metadata via `NxObjsMetaReader.Read(...)`, so specify column and table names matching your PostgreSQL schema:

* **Core Tables and Identifiers**: `PrimaryTable`, `PriTblPKColList`, `IdCol`, `ParentIDCol`, `NameCol`, `DataTypeCol`
* **Management, Lock, and Sync Columns**: `TenantCodeCol` (`tenant_code`), `UpdateAtCol`, `LockedAtCol`, `LockedByCol`
* **Detail, Summary, and Working Tables**: `DetailTableList`, `DetailTblPKJson` (JSON map of table name to PK column array), `InfoTable`, `WorkPriTable`, `WorkDtlTblList`
* **Schema Change Note**: After changing tables or columns, call `NxSchemaCache.Invalidate()` or restart the application to rebuild `NxTypeMap`

### 7.3 Class Inheritance and Implementation Pattern
Because the base CRUD pipeline lives in the base class, a concrete controller typically only needs its route attribute and `CreateMgrInstance` (wired to `tenant_code` / `user_id` resolution), adding hooks or validators as required:

```csharp
[ApiController]
[Route("api/[controller]")]
public class SampleEntityController : NxDataController<SampleEntityObj, Guid> {
    public SampleEntityController(
        IConfiguration config,
        IDatabaseSchemaProvider schemaProvider
        /* Additional auth services as needed */)
        : base(config, schemaProvider) {
    }

    protected override IsrvBaseDataObjMgr<SampleEntityObj, Guid> CreateMgrInstance(Guid userId) {
        // Pass the request-scoped connection (_db), _tenantCode, and userId prepared by the base class
        return new SampleEntitySrvMgr(_db, _tenantCode, userId);
    }

    // Override extension hooks only when needed
    // protected override Task<NxOperationResult<Guid>> BeforeSaveProcess(...) { ... }
}

```

### 7.4 Setup and Smoke-Test Steps

1. **Prepare Database Schema**: Create the parent table, detail tables, PK/FK constraints, `tenant_code`, and timestamp/lock columns in PostgreSQL so `DatabaseSchemaProvider` can read them
2. **Verify Auth and `tenant_code` / `user_id` Retrieval**: Use the standard `NxRebuild` authentication infrastructure during testing/evaluation, or adjust the abstract controller's resolution logic to retrieve `tenant_code` and `user_id` from the enterprise authentication infrastructure when integrating into an enterprise system
3. **Create Entity and Metadata**: Define the `BaseDataObj<TKey>` subclass and `[NxObjsMetaData(...)]` in `NxRebuild.shared` (plus a `NxValidator<TKey>` subclass if custom validation is needed)
4. **Implement Server Manager**: Implement `IsrvBaseDataObjMgr<T, TKey>` covering query loading (`InitializeAsync`), new ID generation (`_GenerateDataID`), and deletion (`DeleteDataAsync`)
5. **Create Concrete Controller**: Inherit from `NxDataController<T, TKey>` and implement `CreateMgrInstance` along with any required extension hooks
6. **Verify Endpoints**: Test `GET catalog` → `GET sync/{refreshedAt}` → `POST DataOpenLatest` → `POST Save/{dataId}` → `POST ReName/{dataId}/{newName}` → `POST Delete` → `POST SetLockStatus` in sequence, confirming tenant enforcement, locking, and conflict branching work as expected

```

```