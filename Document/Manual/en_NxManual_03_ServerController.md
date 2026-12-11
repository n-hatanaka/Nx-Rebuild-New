# Nx Architecture Server Controller Specification (`NxDataController`)

## 1. Overview and Design Principles

`NxDataController<T, TKey>` is the abstract base controller serving as the common server-side foundation for data CRUD, lock control, and synchronized data delivery.

* **Symmetry with Client-Side Sync Wrappers**
  * Just like the client-side Sync wrappers, it executes operations using `BaseDataObj<TKey>` and the server-side manager (`IsrvBaseDataObjMgr<T, TKey>`)
* **Entity-Agnostic Common Pipeline**
  * All endpoints operate based on metadata attributes (`NxObjsMetaDataAttribute`), performing server-side CRUD with identical structure, validation, locking, and transaction control across every entity
* **Localized Extension via Hooks**
  * Concrete controllers do not need to implement core CRUD logic. Override the provided `protected virtual` hook methods only when entity-specific business rules or branching logic are required
* **Authentication / Tenant Boundary Enforcement and Auth Provider Integration**
  * `[Authorize]` is applied across the entire controller, enforcing the per-request resolved tenant (`_tenantCode`) and user (`_userID`) onto all data rows
  * For evaluation or standard setups, `NxRebuild`'s built-in authentication (`UserManager<ApplicationUser>`) works out of the box. When integrating into an enterprise system, use the enterprise's own authentication infrastructure and adapt the authentication resolution entry point in the abstract class (`NxDataController`, e.g., `SetUserInfo()`) to extract and populate `tenant_code` and `user_id`

---

## 2. Common Initialization Pipeline (`CreateObjMgrAsync`)

Every endpoint must call `CreateObjMgrAsync(RecordQuery query)` before executing core logic to construct the per-request execution context.

1. **Resolve User and Tenant Info (`SetUserInfo`)**: Retrieve the logged-in `user_id` and `tenant_code` from `NxRebuild`'s standard authentication provider during testing—or from the adapted authentication resolver in enterprise deployments—and set `_userID` and `_tenantCode` (making them accessible to both the controller and the server-side manager via `CreateMgrInstance`)
2. **Acquire Database Connection (`EnsureConnection`)**: Open a dedicated `NpgsqlConnection` for the request and register it with `HttpContext.Response.RegisterForDispose` for automatic disposal (connection pool return) when the response finishes
3. **Initialize Schema and Type Mapper (`InitializeNxApi`)**: Retrieve the latest schema from `NxSchemaCache` and set the `NxTypeMapper` reference
4. **Instantiate and Initialize Manager**: Instantiate `IsrvBaseDataObjMgr<T, TKey>` via the concrete class's `CreateMgrInstance(uid)` implementation and load target records via `InitializeAsync(query)`

---

## 3. Mapping Between Sync Wrapper Methods and API Endpoints

Client-side Sync wrappers and `NxDataController` endpoints map directly by functional unit.

| Sync Wrapper (Client) | API Endpoint (Server) | Primary Responsibility |
| --- | --- | --- |
| `LoadCatalog`, etc. | `GET catalog` | Fetch lightweight catalog metadata for list and tree rendering |
| `SyncData` / `SyncPageAsync` / `SyncAllChunksAsync` / `SyncOnDemandAsync` | `GET sync/{refreshedAt}` | Synchronize canonical JSON via delta sync, query filters, paging, or target IDs |
| `DataOpenAsync` | `POST DataOpenLatest` | Acquire an edit lock and fetch the latest canonical JSON when opening for edit |
| `SaveAsync` | `POST Save/{dataId}` | Validate, check locks/conflicts, branch-save if needed (per `AllowBranchOnSave`), extend lock, and return result |
| `ReNameAsync` | `POST ReName/{dataId}/{newName}` | Validate rename, verify lock, update DB, release lock, and return result |
| `DeleteDataAsync` | `POST Delete` | Perform per-ID validation, locking, and transactional deletion for multiple IDs |
| `SetLockAsync` / `SetUnLockAsync` / `DataCloseAsync` | `POST SetLockStatus` | Explicitly acquire or release a lock |

---

## 4. Detailed Endpoint Specifications

### 4.1 Catalog Retrieval: `GET catalog`

Returns minimal metadata columns so the client can build list views and hierarchical trees before full synchronization completes.

* **Query Construction**: Converts `RecordQuery` and comma-separated `ids` (if provided) into `q.TargetIds` and runs `CreateObjMgrAsync(q)`
* **Returned Columns**: Primary key columns (`_priTblPkColList`), parent ID (`_parentIdCol`), data name (`_nameColName`), data type (`_dataTypeCol`), lock timestamp (`_lockedAtCol`), and updated timestamp (`_updatedAtCol`)
* **Extension Point**: Override `AddCatalogColumns(obj, row)` to include entity-specific columns in each catalog row

### 4.2 Synchronization and Delta Retrieval: `GET sync/{refreshedAt}`

Handles delta sync, filtered sync, paginated sync, and target-ID sync in a single endpoint.

* **Automatic Delta Filtering**: When custom query criteria (`And`, `Or`, `TargetIds`, `Keyword`) are empty and `refreshedAt > DateTime.MinValue`, automatically adds an `Or` condition for `_updatedAtCol >= refreshedAt` or `_lockedAtCol >= refreshedAt`
* **JSON Serialization**: Serializes each matching object via `obj.TblToJson()` into a list of `SyncItem<TKey>` (`DataId` and `Data`)
* **Return Value (`NxOperationResult<TKey>`)**
  * `SyncItems`: Collection of synchronized records
  * `RefreshedAt`: `DateTime.UtcNow.AddSeconds(-10)` (baseline timestamp with a safety margin for network latency and clock skew)
  * `PageIndex` / `TotalCount` / `TotalPageCnt`: Pagination metadata

### 4.3 Start Edit and Lock Acquisition: `POST DataOpenLatest`

Corresponds to client `DataOpenAsync`; acquires an edit lock and retrieves the latest canonical data.

1. Initializes the manager with the target `dataId` and executes `DataObj._SetLockAsync()`
2. **Record Does Not Exist (`!lockst.Exists`)**: Treats the record as new and returns `LockStatus` (`RawData = null`)
3. **Not Editable (`!lockst.CanEdit || lockst.Result != LockResult.Success`)**: Returns an `Ok` HTTP response with `ValidationErrorCode = LockedByOther` and `LockStatus` as a business-level conflict (without returning the JSON payload)
4. **Editable**: Serializes canonical JSON via `dataObj.TblToJson(dataId, null)` and returns `SyncItems` (1 item) along with `LockStatus`

### 4.4 Save: `POST Save/{dataId}`

Corresponds to client `SaveAsync`; executes validation, lock verification, conflict branch-saving, database persistence, and lock extension end-to-end.

* **Branching Control Property (`AllowBranchOnSave`)**: Controlled on the controller (`protected virtual bool AllowBranchOnSave => true;`) rather than via a query parameter
  * `AllowBranchOnSave == true` (default): When a conflict is detected while saving an existing record, saves as a new record (a branched worldline) instead of overwriting the existing record
  * `AllowBranchOnSave == false`: When a conflict is detected, aborts without writing and returns `BadRequest` (`ValidationErrorCode = LockedByOther`)

#### Processing Flow

1. **Pre-Parse and Structural Validation of Incoming JSON**
   * Deserializes `ReceiveJson` into `List<TableJson>` and verifies that a row exists for the primary table (`_primaryTableName`) before acquiring locks or starting a transaction. Returns `BadRequest` immediately if invalid
2. **Existing or New Object Resolution and Validation**
   * Queries `dataId` via `CreateObjMgrAsync`; uses the existing object (`isNew = false`) if found, or creates a new one via `_dataObjMgr.CreateNewDataObj(default)` (`isNew = true`)
   * Runs `obj._Validate(OperationType.Save, ReceiveJson)` and returns `BadRequest` on failure
3. **JSON ID Extraction and Consistency Check**
   * Reads `rowId` from the primary table row's key column (`obj.IdColName`)
   * When `TKey` is `Guid`, client-generated IDs are required, so an unreadable `rowId` returns an error
   * When saving an existing record (`!isNew`), rejects the request if the locked target (`obj.DataID`) does not match the ID inside the JSON (`rowId`)
4. **Lock Acquisition and Data Branching Determination**
   * Calls `obj._SetLockAsync()`
   * New records (`isNew == true`) cannot conflict, so branching evaluation is skipped
   * For existing records (`!isNew`), checks `lockst.HasError` first; if the lock operation itself failed, returns `BadRequest` without branching
   * Evaluates `ShouldBranchOnSave(obj, lockst, workingRaw)` (default: `!lockst.Exists || !lockst.CanSave`) and stores the result in `SaveBranched`
   * If `SaveBranched == true` and `!AllowBranchOnSave`, writes nothing and returns `BadRequest` (`ValidationErrorCode = LockedByOther`)
5. **Object Switching and ID Assignment Rules on Branch Save (`SaveBranched == true`)**
   * **Switch to a New Object**: Discards the existing `obj` and switches to a fresh instance via `_dataObjMgr.CreateNewDataObj(default)` so old state (`_rawData`, existing lock metadata, etc.) does not carry over. Subsequent steps follow the same path as a new save
   * **`Guid` Key Handling**:
     * On non-branched new saves (`typeof(TKey) == typeof(Guid) && !SaveBranched`), assigns the client-generated `rowId` directly to `obj.DataID`
     * On branch saves (`SaveBranched == true`), the original record's ID cannot be reused, so `rowId` is not assigned and a new ID is generated in the next step
   * **ID Generation and Parent/Child Propagation (`SaveBranched || obj.DataID == default`)**:
     * Generates `realID` via `EnsureIDForSave(obj, tran)` and updates `obj.DataID` as well as `primaryRow[obj.IdColName]`
     * **Detail Table Foreign Keys**: The controller does not rewrite detail rows in the JSON directly. When `JsonToTblAsync` writes detail rows, it automatically overwrites the tenant and parent ID columns in the detail PK with `obj`'s values (`realID`), saving detail rows under the new ID even if the incoming JSON still carries the original ID (assuming the detail PK includes the tenant and parent ID columns)
6. **Tenant Code Enforcement**
   * Overwrites `_tenantCodeCol` across all received tables and rows with the authenticated `_tenantCode`
7. **In-Transaction Write Sequence**
   1. `BeforeSaveProcess(obj, workingRaw, tran)` (pre-save hook; rolls back and returns `BadRequest` on failure)
   2. Sets `_updatedAtCol` on the primary row to `DateTime.UtcNow` and persists via `obj.JsonToTblAsync(saveJson, tran)` (existing detail rows are deleted automatically at the start of `JsonToTblAsync`)
   3. `obj._ReWriteLockInfoAsync(tran, null, null)` (writes/extends lock metadata in DB; newly created and branched rows receive their initial lock here; returns `BadRequest` on failure or foreign lock detection)
   4. `AfterSaveProcess(obj, workingRaw, tran)` (post-save hook; rolls back and returns `BadRequest` on failure)
8. **Commit and Response**
   * Calls `tran.Commit()`
   * Because `obj` is already updated in memory by `JsonToTblAsync` and `_ReWriteLockInfoAsync` within the same transaction, no post-commit re-query is performed; returns `NxOperationResult<TKey>` containing `RawData` (`obj._rawData`), `NewID` (`obj.DataID`), `UpdateAt`, and `DataBranched` (`SaveBranched`)

### 4.5 Rename: `POST ReName/{dataId}/{newName}`

Renames a single record and releases its lock upon completion.

1. Validates the new name with `dataObj._Validate(OperationType.Rename, newName)`
2. Acquires the lock via `dataObj._SetLockAsync()` and verifies `HasError`, `!IsTimeValid`, and `!IsMine`
3. Updates the name in the database via `dataObj.ReNameAsync(newName)`
4. Releases the lock via `await dataObj._SetUnLockAsync()` regardless of success or failure
5. On success, calls `await dataObj._UpdatePropertiesFromTblAsync()` and returns `NxOperationResult<TKey>` containing `RawData` and `UpdateAt`

### 4.6 Delete: `POST Delete`

Accepts `List<TKey> dataLst` and query parameter `softDelete` (default `false`), deleting each ID independently.

* **Per-Item Processing and Partial Success**: For each `dataId`, checks existence, runs `_Validate(OperationType.Delete)`, verifies edit permission via `_SetLockAsync()`, and deletes inside a transaction
* **In-Transaction Sequence (`DeleteInTranAsync`)**
  1. `BeforeDeleteProcess(dataObj, tran)`
  2. `_dataObjMgr.DeleteDataAsync(new List<TKey> { dataObj.DataID }, softDelete, tran)`
  3. `AfterDeleteProcess(dataId, tran)`
* **Rollback and Lock Release on Failure**: If validation, lock acquisition, deletion, or an exception fails for an item, records its ID in `FailedIds` (attempting `_SetUnLockAsync()` if locked) and continues processing remaining IDs. Sets `firstFailure`'s error codes on `NxOperationResult<TKey>` only if all items fail

### 4.7 Lock State Control: `POST SetLockStatus`

Accepts `LockCommand<TKey>` (`DataId`, `doLock`) to explicitly manage lock state.

* Calls `dataObj._SetLockAsync()` when `doLock == true`, or `dataObj._SetUnLockAsync()` when `doLock == false`
* Wraps the resulting `LockStatus` in `NxOperationResult<TKey>` (setting `OperationErrorCode = ServerException` if `lockStatus.HasError` is `true`)

---

## 5. Extension Hooks and Properties for Derived Controllers

Override the following `virtual` / `abstract` members in concrete controllers when custom business logic, branching rules, ID generation, or catalog columns are needed. `SaveBranched` can also be inspected inside save hooks.

| Member Name | Invocation Timing / Usage | Primary Responsibility |
| --- | --- | --- |
| `CreateMgrInstance(Guid userId)` | Inside `CreateObjMgrAsync` (required) | Instantiate the entity-specific server-side manager (passing `_tenantCode` as needed) |
| `AddCatalogColumns(obj, row)` | During `Catalog` row construction | Append custom entity columns to catalog response rows |
| `AllowBranchOnSave` (`protected virtual bool`) | Existing record save in `SaveAsync` (after `ShouldBranchOnSave`) | Fix whether conflict branching is allowed per entity controller (default: `true`; override to `false` to reject conflicts) |
| `ShouldBranchOnSave(existing, lockst, workingRaw)` | Existing record save in `SaveAsync` (right after lock check) | Determine whether to branch-save as a new record on conflict (default: `!lockst.Exists || !lockst.CanSave`) |
| `SaveBranched` (`protected bool`) | Readable inside pre/post-save hooks in `SaveAsync` | Indicates whether the current save request performed a branch save |
| `EnsureIDForSave(obj, tran)` | New save or branch save in `SaveAsync` | Implement custom ID generation (e.g., sequence tables) |
| `BeforeSaveProcess(obj, workingRaw, tran)` | Immediately before `JsonToTblAsync` in `SaveAsync` | Run pre-save business checks or adjust `workingRaw` (rolls back on failure) |
| `AfterSaveProcess(obj, workingRaw, tran)` | Immediately after lock extension and before commit in `SaveAsync` | Update related tables, audit logs, or aggregates in the same transaction (can branch behavior via `SaveBranched`) |
| `BeforeDeleteProcess(obj, tran)` | Immediately before deletion in `DeleteInTranAsync` | Run pre-delete checks or prepare related data (rolls back on failure) |
| `AfterDeleteProcess(DataID, tran)` | Immediately after deletion and before commit in `DeleteInTranAsync` | Clean up related data or record logs in the same transaction |

---

## 6. Required Modules and Prerequisites (Server Controller)

Configuring server-side CRUD, sync delivery, and concurrency control with `NxDataController<T, TKey>` requires the following modules and prerequisites:

* **Controller, Schema Cache, and DB Schema Provider**
  * `NxDataController.cs` (`NxDataController<T, TKey>`): Catalog, sync, lock, save, rename, and delete endpoints plus the common execution pipeline
  * `NxSchemaCache.cs` (`NxSchemaCache`): In-process `NxTypeMap` cache management (`GetAsync` / `Invalidate`)
  * `DBSchemaProvider.cs` (`IDatabaseSchemaProvider`, `DatabaseSchemaProvider`): Queries PostgreSQL `information_schema` for tables, columns, PKs, and FKs and converts them into `ConvertedTableSchema`
* **Authentication Infrastructure and `tenant_code` / `user_id` Resolution**
  * Standard `NxRebuild` authentication (`UserManager<ApplicationUser>`) works directly for testing and default setups; for enterprise deployments, integrate your corporate authentication provider and adapt `SetUserInfo()` in `NxDataController` to resolve `tenant_code` (`Guid`) and `user_id` (`Guid`)
  * Ensure both the controller and the server-side manager consistently reference `_tenantCode` and `_userID`
* **Shared Core, Entities, and Server-Side Manager**
  * `BaseDataObj<TKey>` subclasses in `NxRebuild.shared` decorated with `[NxObjsMetaData]`, along with `NxValidator<TKey>`, `NxTypeMapper`, `NxOperationResult<TKey>`, `LockState` (`LockStatus` / `LockCommand` / `LockResult`), `NxDataType`, and `RecordQuery` / `Condition`
  * Server-side manager implementing `IsrvBaseDataObjMgr<T, TKey>`, plus `Npgsql`, `Dapper`, and connection string configuration (`DefaultConnection`)

---

## 7. End-to-End Flow for Building Server CRUD (Adding a New Entity)

Assuming the PostgreSQL tables, primary keys, foreign keys, and management columns such as `tenant_code` are already created, follow this standard workflow to stand up server CRUD for a new entity.

### 7.1 Required File Structure and Responsibilities

| Layer / Location | File / Class Type | Primary Responsibility |
| --- | --- | --- |
| `NxRebuild.shared` (Entity) | `BaseDataObj<TKey>` subclass | Define entity properties and apply the `[NxObjsMetaData(...)]` attribute |
| `NxRebuild.shared` (Validation, optional) | `NxValidator<TKey>` subclass | Implement entity-specific save, delete, and rename validation rules |
| Auth Provider (Standard or Enterprise) | `UserManager<ApplicationUser>` / Auth resolver | Verify authentication state and resolve `tenant_code` and `user_id` |
| `NxRebuild.Api` (Shared Infra) | `DatabaseSchemaProvider` / `NxSchemaCache` | Extract PostgreSQL schema and cache `NxTypeMap` |
| `NxRebuild.Api` (Server Mgr) | `IsrvBaseDataObjMgr<T, TKey>` implementation | Execute scoped loading (`tenant_code` / `user_id`), ID generation, and deletion |
| `NxRebuild.Api` (Controller) | `NxDataController<T, TKey>` subclass | Define API routes, implement `CreateMgrInstance`, and override needed hooks |

### 7.2 Defining Metadata (`NxObjsMetaDataAttribute`)

`NxDataController<T, TKey>` and `NxValidator<TKey>` read metadata via `NxObjsMetaReader.Read(...)`, so all table and column names must match the actual PostgreSQL schema.

* **Core Tables and Identifiers**: `PrimaryTable`, `PriTblPKColList`, `IdCol`, `ParentIDCol`, `NameCol`, `DataTypeCol`
* **Management, Lock, and Sync Columns**: `TenantCodeCol` (`tenant_code`), `UpdatedAtCol`, `LockedAtCol`, `LockedByCol`
* **Detail, Info, and Working Tables**: `DetailTableList`, `DetailTblPKJson` (JSON map of detail table names to PK column arrays), `InfoTable`, `WorkPriTable`, `WorkDtlTblList`
* **Schema Update Note**: Whenever tables or columns change, call `NxSchemaCache.Invalidate()` or restart the application to rebuild `NxTypeMap`

### 7.3 Class Inheritance and Implementation Pattern

Because the core CRUD pipeline is encapsulated in the base class, a concrete controller only needs route attributes, `CreateMgrInstance` (plus auth resolution wiring for `tenant_code` / `user_id`), and any optional hook overrides.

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
        // Instantiate using the per-request connection (_db), _tenantCode, and userId provided by the base class
        return new SampleEntitySrvMgr(_db, _tenantCode, userId);
    }

    // Override extension hooks only when needed
    // protected override bool AllowBranchOnSave => false;
    // protected override bool ShouldBranchOnSave(BaseDataObj<Guid> existing, LockStatus lockst, List<TableJson> workingRaw) { ... }
    // protected override Task<NxOperationResult<Guid>> BeforeSaveProcess(...) { ... }
}