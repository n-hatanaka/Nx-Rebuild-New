# Nx Architecture: Server Controller Specification (`NxDataController`)

## 1. Overview & Design Principles

`NxDataController<T, TKey>` is an abstract base controller that provides a unified server-side infrastructure for data CRUD operations, concurrency lock management, and synchronization delivery.

* **Symmetry with Client Sync Wrappers**: Just like the client-side Sync wrappers, it executes operations using `BaseDataObj<TKey>` and a server-side manager (`IsrvBaseDataObjMgr<T, TKey>`).
* **Entity-Agnostic Common Pipeline**: All endpoints operate dynamically based on metadata attributes (`NxObjsMetaDataAttribute`), ensuring that every entity follows the exact same pipeline for validation, locking, and transaction control.
* **Localized Extension via Hooks**: Concrete controllers do not need to implement standard CRUD logic. When entity-specific business rules are required, only the provided `protected virtual` hooks need to be overridden.
* **Authentication & Tenant Boundary Enforcement**: `[Authorize]` is applied at the controller level, and the `_tenantCode` resolved from the authenticated user is forcibly injected into every row across all tables on save.

---

## 2. Common Initialization Pipeline (`CreateObjMgrAsync`)

Before executing core logic, every endpoint invokes `CreateObjMgrAsync(RecordQuery query)` to establish a per-request execution context:

1. **Resolve User & Tenant Context (`SetUserInfo`)**: Retrieves the authenticated user via `UserManager<ApplicationUser>` and resolves `_userID` and `_tenantCode`.
2. **Ensure Database Connection (`EnsureConnection`)**: Opens a request-scoped `NpgsqlConnection` and registers it with `HttpContext.Response.RegisterForDispose` so it is cleanly disposed (and returned to the connection pool) at the end of the request.
3. **Initialize Schema & Type Mapper (`InitializeNxApi`)**: Fetches the latest database schema from `NxSchemaCache` and updates the `NxTypeMapper` reference.
4. **Instantiate & Initialize Manager**: Instantiates `IsrvBaseDataObjMgr<T, TKey>` via the abstract `CreateMgrInstance(uid)` method and loads target data through `InitializeAsync(query)`.

---

## 3. Mapping Between Sync Wrapper Methods and API Endpoints

Client-side Sync wrapper methods correspond directly to `NxDataController` endpoints by functional responsibility:

| Client Sync Wrapper | Server API Endpoint | Primary Responsibility |
| :--- | :--- | :--- |
| `LoadCatalog`, etc. | `GET catalog` | Retrieves lightweight catalog metadata for lists and tree views |
| `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync` | `GET sync/{refreshedAt}` | Performs delta sync, filtered queries, paged sync, and on-demand ID sync |
| `DataOpenAsync` | `POST DataOpenLatest` | Acquires an edit lock and retrieves the latest authoritative JSON |
| `SaveAsync` | `POST Save/{dataId}` | Validates data, handles conflict branching, persists to DB, and refreshes lock |
| `ReNameAsync` | `POST ReName/{dataId}/{newName}` | Validates rename, verifies lock, updates DB name, and releases lock |
| `DeleteDataAsync` | `POST Delete` | Performs per-ID validation, locking, and transactional deletion |
| `SetLockAsync` / `SetUnLockAsync` / `DataCloseAsync` | `POST SetLockStatus` | Explicitly acquires or releases an edit lock |

---

## 4. Endpoint Specifications

### 4.1 Catalog Retrieval: `GET catalog`
Returns minimal metadata columns so the client can build lists or hierarchies before full synchronization completes.

* **Query Construction**: Converts `RecordQuery` and optional comma-separated `ids` into `q.TargetIds`, then runs `CreateObjMgrAsync(q)`.
* **Returned Columns**: Primary key columns (`_priTblPkColList`), parent ID (`_parentIdCol`), data name (`_nameColName`), data type (`_dataTypeCol`), locked timestamp (`_lockedAtCol`), and updated timestamp (`_updateAtCol`).
* **Extension Point**: Override `AddCatalogColumns(obj, row)` to append entity-specific columns to each catalog row.

### 4.2 Synchronization & Delta Fetch: `GET sync/{refreshedAt}`
Handles delta synchronization, filtered searches, pagination, and on-demand ID synchronization.

* **Automatic Delta Filtering**: When custom filters (`And`, `Or`, `TargetIds`, `Keyword`) are empty and `refreshedAt > DateTime.MinValue`, `_updateAtCol >= refreshedAt` and `_lockedAtCol >= refreshedAt` are automatically added as `Or` conditions.
* **JSON Serialization**: Serializes each matching object via `obj.TblToJson()` and populates a list of `SyncItem<TKey>` (`DataId` and `Data`).
* **Return Value (`NxOperationResult<TKey>`)**:
  * `SyncItems`: List of synchronized records.
  * `RefreshedAt`: `DateTime.UtcNow.AddSeconds(-10)` (includes a 10-second safety margin to absorb network latency and clock skew).
  * `PageIndex` / `TotalCount` / `TotalPageCnt`: Pagination metadata.

### 4.3 Open for Editing & Acquire Lock: `POST DataOpenLatest`
Corresponds to client `DataOpenAsync`, securing an edit lock and returning the latest server-side record.

1. Initializes the manager for `dataId` and invokes `DataObj._SetLockAsync()`.
2. **Record Does Not Exist (`!lockst.Exists`)**: Treats the request as a new record and returns `LockStatus` with `RawData = null`.
3. **Not Editable (`!lockst.CanEdit || lockst.Result != LockResult.Success`)**: Returns an HTTP `200 OK` business response containing `ValidationErrorCode = LockedByOther` and `LockStatus` (no JSON payload is returned).
4. **Editable**: Serializes the authoritative data via `dataObj.TblToJson(dataId, null)` and returns `SyncItems` (1 item) along with `LockStatus`.

### 4.4 Save: `POST Save/{dataId}`
Corresponds to client `SaveAsync`, handling validation, conflict branching, transactional persistence, lock renewal, and property refresh in a single pipeline.

1. **Validation**: Runs `obj._Validate(OperationType.Save, ReceiveJson)` on the existing or newly instantiated object. Returns `BadRequest` on failure.
2. **Lock Check & Conflict Branching**:
   * Calls `obj._SetLockAsync()`.
   * If `!lockst.CanSave` (e.g., concurrent update or lock held by another user), the save is not rejected; instead, `conflictDetected = true` is set.
   * For new records or when `conflictDetected == true`, a new ID is generated via `EnsureIDForSave(obj, tran)` and assigned to both the parent row and all child table rows so the changes are preserved as a branched record.
3. **Tenant Code Enforcement**: Overwrites `_tenantCodeCol` with the authenticated `_tenantCode` across every row of every table in `workingRaw`.
4. **Transactional Write Sequence**:
   1. `obj._DeleteDetailQueryExecAsync(tran)` (deletes existing child detail rows).
   2. `BeforeSaveProcess(obj, workingRaw, tran)` (pre-save hook).
   3. Sets `_updateAtCol` on the parent row to `DateTime.UtcNow` and writes data via `obj.JsonToTblAsync(SaveJson, tran)`.
   4. `obj._ReWriteLockInfoAsync(tran, null, null)` (re-applies and extends lock metadata overwritten during JSON persistence).
   5. `AfterSaveProcess(obj, workingRaw, tran)` (post-save hook).
5. **Commit & Response**: Commits the transaction, refreshes in-memory properties via `obj._UpdatePropertiesFromTblAsync()`, and returns `NxOperationResult<TKey>` containing `RawData`, `NewID`, `UpdateAt`, and `DataBranched`.

### 4.5 Rename: `POST ReName/{dataId}/{newName}`
Renames a single record and releases its lock upon completion.

1. Validates the new name via `dataObj._Validate(OperationType.Rename, newName)`.
2. Acquires the lock via `dataObj._SetLockAsync()` and verifies `HasError`, `!IsTimeValid`, and `!IsMine`.
3. Executes `dataObj.ReNameAsync(newName)` to update the database.
4. Releases the lock via `await dataObj._SetUnLockAsync()` regardless of success or failure.
5. On success, runs `await dataObj._UpdatePropertiesFromTblAsync()` and returns `NxOperationResult<TKey>` with `RawData` and `UpdateAt`.

### 4.6 Delete: `POST Delete`
Accepts `List<TKey> dataLst` and query parameter `softDelete` (default: `false`), processing each ID independently to support partial success.

* **Per-Item Processing & Partial Success**: For each `dataId`, performs existence check $\rightarrow$ `_Validate(OperationType.Delete)` $\rightarrow$ `_SetLockAsync()` ownership check $\rightarrow$ transactional deletion.
* **Transactional Execution Order (`DeleteInTranAsync`)**:
  1. `BeforeDeleteProcess(dataObj, tran)`
  2. `_dataObjMgr.DeleteDataAsync(new List<TKey> { dataObj.DataID }, softDelete, tran)`
  3. `AfterDeleteProcess(dataId, tran)`
* **Failure Rollback & Lock Cleanup**: If validation, locking, deletion, or an exception fails for a specific ID, that ID is added to `FailedIds` (attempting `_SetUnLockAsync()` if locked) while remaining IDs continue processing. Error codes from `firstFailure` are populated on the root `NxOperationResult<TKey>` only when all items fail.

### 4.7 Lock Status Control: `POST SetLockStatus`
Accepts `LockCommand<TKey>` (`DataId`, `doLock`) to explicitly acquire or release a lock.

* Executes `dataObj._SetLockAsync()` when `doLock == true`, or `dataObj._SetUnLockAsync()` when `doLock == false`.
* Wraps the resulting `LockStatus` in `NxOperationResult<TKey>` (setting `OperationErrorCode = ServerException` if `lockStatus.HasError` is `true`).

---

## 5. Extension Hooks for Concrete Controllers

Override the following `protected virtual` methods in derived controllers when entity-specific logic, custom ID generation, or extra catalog columns are needed:

| Hook Method | Invocation Timing | Primary Use Case |
| :--- | :--- | :--- |
| `CreateMgrInstance(Guid userId)` | Inside `CreateObjMgrAsync` (Required) | Instantiates the entity-specific server-side data manager |
| `AddCatalogColumns(obj, row)` | During row construction in `Catalog` | Adds custom entity-specific columns to catalog rows |
| `EnsureIDForSave(obj, tran)` | On new save or conflict branch in `SaveAsync` | Implements custom ID generation (e.g., sequence tables) |
| `BeforeSaveProcess(obj, workingRaw, tran)` | Immediately before `JsonToTblAsync` in `SaveAsync` | Pre-save business validation or `workingRaw` transformation (rolls back on failure) |
| `AfterSaveProcess(obj, workingRaw, tran)` | After lock rewrite and before commit in `SaveAsync` | Transactional side effects such as related table updates, audit logs, or aggregations |
| `BeforeDeleteProcess(obj, tran)` | Immediately before deletion in `DeleteInTranAsync` | Pre-delete validation or dependent record checks (rolls back on failure) |
| `AfterDeleteProcess(DataID, tran)` | Immediately after deletion in `DeleteInTranAsync` | Post-delete cleanup or audit logging within the same transaction |

---

## 6. End-to-End Server CRUD Implementation Workflow

Assuming the PostgreSQL database schema (tables, primary keys, foreign keys, and management columns such as `tenant_code`) is already provisioned, follow this standard workflow to implement server-side CRUD for a new entity.

### 6.1 Required Files & Responsibilities

| Layer / Project | File / Class Type | Primary Responsibility |
| :--- | :--- | :--- |
| `NxRebuild.shared` (Entity) | `BaseDataObj<TKey>` subclass | Defines the entity model and `[NxObjsMetaData(...)]` attribute |
| `NxRebuild.shared` (Validation, Optional) | `NxValidator<TKey>` subclass | Implements entity-specific save, delete, and rename validation rules |
| `NxRebuild.Api` (Shared Infrastructure) | `DatabaseSchemaProvider` / `NxSchemaCache` / `GetScmController` | Reads PostgreSQL schema metadata, caches `NxTypeMap`, and serves allowed master tables |
| `NxRebuild.Api` (Server Manager) | `IsrvBaseDataObjMgr<T, TKey>` implementation | Handles query-based data loading, ID generation, and deletion execution |
| `NxRebuild.Api` (Controller) | `NxDataController<T, TKey>` subclass | Defines API route, implements `CreateMgrInstance`, and overrides optional hooks |

### 6.2 Defining Metadata (`NxObjsMetaDataAttribute`)
Both `NxDataController<T, TKey>` and `NxValidator<TKey>` inspect entity metadata via `NxObjsMetaReader.Read(...)`. Ensure all configured table and column names match the PostgreSQL schema:

* **Core Tables & Identifiers**: `PrimaryTable`, `PriTblPKColList`, `IdCol`, `ParentIDCol`, `NameCol`, `DataTypeCol`
* **Management, Lock & Sync Columns**: `TenantCodeCol` (`tenant_code`), `UpdateAtCol`, `LockedAtCol`, `LockedByCol`
* **Detail, Summary & Work Tables**: `DetailTableList`, `DetailTblPKJson` (JSON mapping table names to PK column arrays), `InfoTable`, `WorkPriTable`, `WorkDtlTblList`
* **Schema Refresh Note**: Whenever database tables or columns are modified, invoke `NxSchemaCache.Invalidate()` or restart the application so `NxTypeMap` is rebuilt from the latest schema.

### 6.3 Class Inheritance & Implementation Pattern
Because the core CRUD pipeline is encapsulated in the base class, concrete controllers only require a route attribute and `CreateMgrInstance` as a baseline, adding hooks or custom validators only when needed:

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
        // Instantiate the server-side manager using the request-scoped connection (_db) and userId
        return new SampleEntitySrvMgr(_db, userId);
    }

    // Override extension hooks only when entity-specific behavior is required:
    // protected override Task<NxOperationResult<Guid>> BeforeSaveProcess(...) { ... }
}
```

### 6.4 Step-by-Step Build & Verification Checklist
1. **Provision Database Schema**: Create parent/detail tables, primary/foreign keys, `tenant_code`, and timestamp/lock columns in PostgreSQL so `DatabaseSchemaProvider` can inspect them.
2. **Define Entity & Metadata**: Create the `BaseDataObj<TKey>` subclass annotated with `[NxObjsMetaData(...)]` in `NxRebuild.shared` (and a `NxValidator<TKey>` subclass if custom validation is needed).
3. **Implement Server Manager**: Implement `IsrvBaseDataObjMgr<T, TKey>` to support filtered loading (`InitializeAsync`), ID generation (`_GenerateDataID`), and deletion (`DeleteDataAsync`).
4. **Create Concrete Controller**: Inherit from `NxDataController<T, TKey>`, implement `CreateMgrInstance`, and override any required hooks (if a master table requires direct read sync, register it in `GetScmController.AllowedTables`).
5. **Verify Endpoints**: Test `GET catalog` $\rightarrow$ `GET sync/{refreshedAt}` $\rightarrow$ `POST DataOpenLatest` $\rightarrow$ `POST Save/{dataId}` $\rightarrow$ `POST ReName/{dataId}/{newName}` $\rightarrow$ `POST Delete` $\rightarrow$ `POST SetLockStatus` to confirm tenant enforcement, lock ownership, conflict branching, and `NxOperationResult<TKey>` responses.