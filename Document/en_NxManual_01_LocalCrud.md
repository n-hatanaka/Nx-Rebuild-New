# Nx Architecture Manual (Local CRUD Edition)

## 1. Entity Types Supported

In the Nx architecture (`NxRebuild.shared`), you can handle the following three types of entities depending on how data is grouped.

* **Single Record (1 table, 1 record)**
  * A simple entity consisting of a single record in a primary table (no detail tables).
* **Multiple Records (1 entity = a collection of multiple records)**
  * A structure where a collection of multiple base records is treated as "one entity," such as a receipt (header plus multiple line items) or a dish/recipe (dish metadata plus multiple ingredient records).
* **Multiple Tables, Multiple Records**
  * A structure where a single entity spans multiple tables and multiple records (e.g., a dish header plus ingredient details plus preparation step details)[span_0](start_span)[span_0](end_span)[span_1](start_span)[span_1](end_span)[span_2](start_span)[span_2](end_span).

---

## 2. Entity Structure and Schema Design

When handling an entity that spans multiple records or multiple tables and multiple records, you must design the database schema with **one record in the primary table** as metadata/header information that groups them into a single entity, and **one or more detail records in detail table(s)** as the line/detail data[span_3](start_span)[span_3](end_span).

### Primary Table (Authoritative Record / Metadata)

This is the parent table that unifies the entity as a whole[span_4](start_span)[span_4](end_span)[span_5](start_span)[span_5](end_span). System columns are specified via the metadata attribute (`[NxObjsMetaData]`), and other application-specific columns are loaded without special configuration[span_6](start_span)[span_6](end_span)[span_7](start_span)[span_7](end_span).

* **Key managed items**
  * Entity identification & attributes: ID (`IdCol`), entity name (`NameCol`), data type (`DataTypeCol` / `NxDataType`)
  * Hierarchy management item: parent data ID (`ParentIDCol`)
    * Used when displaying entity management/lists in a folder tree view in the UI. If the UI does not support or need a tree view, you do not need to set it.
  * Tenant boundary: tenant code (`TenantCodeCol`)
  * Update & exclusive lock management: updated timestamp (`UpdateAtCol`), locked timestamp (`LockedAtCol`), locking user (`LockedByCol`)
  * Application-specific data: loaded automatically without special configuration[span_8](start_span)[span_8](end_span)[span_9](start_span)[span_9](end_span)[span_10](start_span)[span_10](end_span)

### Detail Table (Line Items)

This table holds the detail/line records of an entity[span_11](start_span)[span_11](end_span)[span_12](start_span)[span_12](end_span). It can hold multiple records for a single entity, and the primary table serves to group these records into one entity[span_13](start_span)[span_13](end_span). Multiple detail tables are also supported[span_14](start_span)[span_14](end_span)[span_15](start_span)[span_15](end_span).

* **Required columns**
  * Data ID configured in the primary table (foreign/linking ID to the parent: `IdCol`)
  * Tenant ID (`TenantCodeCol`)
  * Key(s) uniquely identifying each detail row (defined in `DetailTblPKJson`)
  * Other application-specific data[span_16](start_span)[span_16](end_span)[span_17](start_span)[span_17](end_span)[span_18](start_span)[span_18](end_span)

---

## 3. Metadata Attribute (`[NxObjsMetaData]`) Configuration

Define the entity structure by applying `[NxObjsMetaData]` to a concrete class inheriting from `BaseDataObj<TKey>`[span_19](start_span)[span_19](end_span).

| Property | Required / Optional | Role |
| :--- | :--- | :--- |
| `PrimaryTable` | Required | Primary table name |
| `PriTblPKColList` | Required | Array of PK column names for the primary table (supports composite PKs) |
| `IdCol` | Required | Column name for the entity ID |
| `TenantCodeCol` | Required | Column name for the tenant code |
| `NameCol` | Optional | Column name for the entity name |
| `DataTypeCol` / `DataType` | Optional | Data type (use `DataTypeCol` if a column exists; otherwise use fixed `DataType`) |
| `ParentIDCol` | Optional | Column name for parent data ID (**set only when the UI displays a folder tree**) |
| `RootName` | Optional | Root node name when displaying a folder tree (no root node is created if omitted) |
| `DetailTableList` | Optional | Array of detail table names (multiple allowed) |
| `DetailTblPKJson` | Required when details exist | PK definition per detail table (JSON format) |
| `UpdateAtCol` / `LockedAtCol` / `LockedByCol` | Optional | Column names for updated timestamp, locked timestamp, and locking user |
| `WorkPriTable` / `WorkDtlTblList` | Optional | Working primary/detail table names (specify the same table names as the authoritative tables if not using separate work tables)[span_20](start_span)[span_20](end_span)[span_21](start_span)[span_21](end_span)[span_22](start_span)[span_22](end_span)

---

## 4. Manager (`BaseDataObjMgr`) Role and Usage

The manager (`BaseDataObjMgr<T, TKey>`, along with `IBaseDataObjMgr` and `IsrvBaseDataObjMgr`) manages, creates, queries, and deletes collections of entity instances (`BaseDataObj<TKey>`)[span_23](start_span)[span_23](end_span). Individual data operations belong to each `DataObj`, while **collection-level management and list operations belong to the `Mgr`**[span_24](start_span)[span_24](end_span)[span_25](start_span)[span_25](end_span).

### Key Responsibilities

* **Holding and retrieving entity lists**: Holds loaded objects in `_dataList` (`DataList`) and supports lookup via `Get(id)` and `BuildGetIndex()`
* **Creating and registering new objects**: Creates an instance with initial values, tenant, user, PK/FK, ID, etc. via `CreateNewDataObj(parentID)`, and registers it in the list with parent linking via `InsertNewDataItem(obj)` (`CreateNewFolderAsync` is also provided for creating folders)
* **Conditional querying and retrieval (`RecordQuery`)**: Retrieves records from the database via `InitializeAsync(query)` or `_LoadRecordsAsync(query)`. Tenant boundaries (`TenantCode`), `ForeignKeys`, and fixed PKs are automatically included in conditions
* **Specifying structural parents (`ForeignKeys`)**: When handling hierarchical data, set the structural parent (e.g., menu/kondate ID when handling dish items within a menu) in `ForeignKeys`. Configured keys and values are reflected in manager queries, new object creation, and `DataObj`'s `BuildWhere` (when the target table has that column)
* **Parent linking for UI folder trees (`ParentID` / `RootName`)**: When displaying a folder tree in the UI, `SetParent(obj)` / `SetParentAll()` links `ParentDataObj` based on `ParentID` (creating a root node on the client side when `RootName` is specified)
* **Batch deletion, JSON exchange, and copy reception**: Provides sequential deletion with validation via `DeleteDataAsync`, JSON serialization/distribution via `LoadMultipleDataAsJson` / `DistributeJsonDataAsync`, and data reception via `ReceiveDataAsync`[span_26](start_span)[span_26](end_span)[span_27](start_span)[span_27](end_span)

### How to Use `RecordQuery` and Important Caveats

Pass search conditions, sorting, paging, and target IDs in a `RecordQuery` instance to `InitializeAsync(query)` or `_LoadRecordsAsync(query)`[span_28](start_span)[span_28](end_span). Operators (`=`, `<>`, `>`, `<`, `>=`, `<=`, `LIKE`) are specified as strings[span_29](start_span)[span_29](end_span).

var q = new RecordQuery {
    And = new List<Condition> {
        new Condition { Column = "Status", Operator = "=", Value = 1 }
    },
    Or = new List<Condition> {
        new Condition { Column = "CategoryCode", Operator = "=", Value = "A" },
        new Condition { Column = "CategoryCode", Operator = "=", Value = "B" }
    },
    TargetIds = new List<object> { 101, 102 },
    OrderBy = "Id",
    OrderDesc = false,
    PageIndex = 0,
    PageSize = 50
};

await mgr.InitializeAsync(q);[span_30](start_span)[span_30](end_span)

* **Caveats (discrepancies with in-code comments)**
  * Method names in the top class comment examples (such as `Initialize(...)` and `BuildSql(...)`) differ from the actual implementation (`InitializeAsync`, `_LoadRecordsAsync`, `_BuildSql`), so avoid copying them verbatim.
  * Although `RecordQuery` has a `Keyword` property, the base `_BuildSql` does not generate SQL for `Keyword`; if you need keyword search, override `_BuildSql` in a derived class.
  * `Condition.Operator` enforces an allow-list (`=`, `<>`, `>`, `<`, `>=`, `<=`, `LIKE`), and `_BuildSql` also handles `Value == null` as well as `IS NULL` / `IS NOT NULL`[span_31](start_span)[span_31](end_span).

### Basic Usage Flow

1. **Instantiate**: Create a derived manager by passing `DBcon`, `TenantCode`, and `CurrentUserID` (the constructor reads `[NxObjsMetaData]`)[span_32](start_span)[span_32](end_span)[span_33](start_span)[span_33](end_span).
2. **Set filter/context keys (if needed)**: Set `ForeignKeys` (e.g., `["kondate_id"] = kondateId`) when there is a structural parent, and set `PrimaryPKDict` when there are fixed PK columns[span_34](start_span)[span_34](end_span)[span_35](start_span)[span_35](end_span).
3. **Initialize and load**: Call `await mgr.InitializeAsync(query);` to load records (do not access the database inside the constructor)[span_36](start_span)[span_36](end_span)[span_37](start_span)[span_37](end_span).
4. **Operate**: Retrieve target entities from `mgr.DataList` or `mgr.Get(id)` to edit/save, create new ones via `mgr.CreateNewDataObj(...)`, or delete via `mgr.DeleteDataAsync(...)`[span_38](start_span)[span_38](end_span)[span_39](start_span)[span_39](end_span)[span_40](start_span)[span_40](end_span).

---

## 5. Basic Local CRUD Operations and Guidelines

With this foundation in place, the architecture can be used as the **core for local data CRUD and standalone system development**. Even when sync wrappers are added later, the UI primarily relies on these same CRUD methods[span_41](start_span)[span_41](end_span)[span_42](start_span)[span_42](end_span)[span_43](start_span)[span_43](end_span).

### Basic Operation Flow

* **Loading lists and data**
  * Instantiate the manager, configure `ForeignKeys` or `RecordQuery` as needed, and call `await mgr.InitializeAsync(query)`.
  * Reference loaded entities through `mgr.DataList` or `mgr.Get(id)`.
* **Creating and saving**
  * Create a new object with `mgr.CreateNewDataObj(parentID)`.
  * Create a working dictionary (working memory), populate values, and save with `await obj.SaveAsync(workingDict)`.
  * Once creation is confirmed, add the object to the manager's list (and link parent) via `mgr.InsertNewDataItem(obj)`.
* **Editing and saving existing data**
  * Call `await obj.DataOpenAsync()` when starting edit (preparing working tables if used), save changes via `await obj.SaveAsync(workingDict)`, and call `await obj.DataCloseAsync()` when closing.
* **Deleting**
  * Call `await mgr.DeleteDataAsync(ids, softDelete: false)` on the manager[span_44](start_span)[span_44](end_span)[span_45](start_span)[span_45](end_span)[span_46](start_span)[span_46](end_span).

### Key Implementation Guidelines

* **Access via interfaces**
  * When operating on objects or managers, depend on interfaces (`IBaseDataObj<TKey>`, `IBaseDataObjMgr<T, TKey>`, and entity/manager-specific interfaces) rather than concrete classes whenever possible.
* **Avoid calling underscore-prefixed (`_`) methods directly**
  * Several internal methods that would ideally be `protected` are `public` so communication/sync wrapper classes can invoke them.
  * Avoid calling `_`-prefixed methods (such as `_SetProperties`, `_RemoveFromList`, `_LoadRecordsAsync`, `_BuildSql`) directly from regular application or UI code; use standard public methods and interfaces instead[span_47](start_span)[span_47](end_span)[span_48](start_span)[span_48](end_span)[span_49](start_span)[span_49](end_span).

---

## 6. Entity Creation, Editing, Saving, and Deletion Flow

In local data scenarios, the entity lifecycle is driven by combining `DataObj` and `Mgr`[span_50](start_span)[span_50](end_span)[span_51](start_span)[span_51](end_span)[span_52](start_span)[span_52](end_span)[span_53](start_span)[span_53](end_span). Exact steps vary slightly by screen and entity design, but the standard flows are as follows[span_54](start_span)[span_54](end_span)[span_55](start_span)[span_55](end_span)[span_56](start_span)[span_56](end_span)[span_57](start_span)[span_57](end_span).

### 1. Creation Flow

Creation generally follows either "open edit screen and then save" or "save temporarily to a working area first and then open edit screen[span_58](start_span)[span_59](start_span)"[span_58](end_span)[span_59](end_span).

* **Standard pattern (`CreateNewDataObj` -> edit -> `SaveAsync` -> `InsertNewDataItem`)**
  * The list view opens the edit screen with a new ID (such as `0` or `Guid.Empty`) and `ParentID`.
  * The edit screen instantiates a new entity via `mgr.CreateNewDataObj(parentID)`.
  * It prepares working memory via `CreateWorkingMemory(workingRaw)` (and `CreateWorkingDetailTables(workingSubTables)` if detail tables are used) and sets input values.
  * It saves with `await obj.SaveAsync(workingRaw, workingSubTables)`, and upon success registers the object in the manager via `mgr.InsertNewDataItem(obj)`.
* **Pre-save to working table pattern (as seen in dish editing)**
  * After creating an instance with `CreateNewDataObj`, some implementations temporarily persist to a working table via `SaveWorkingAsync` before full editing and final `SaveAsync`, using flags such as `_committed` to prevent duplicate registration and manage `DataCloseAsync` behavior[span_60](start_span)[span_60](end_span)[span_61](start_span)[span_61](end_span)[span_62](start_span)[span_62](end_span)[span_63](start_span)[span_63](end_span).

### 2. Editing and Saving Existing Data

* **Begin edit (`DataOpenAsync`)**
  * When editing an existing entity, call `await obj.DataOpenAsync()` first (if working tables are used, working data is cleared/copied and edit/lock state is prepared)[span_64](start_span)[span_64](end_span)[span_65](start_span)[span_65](end_span)[span_66](start_span)[span_66](end_span).
* **Populate working memory and edit**
  * Copy data into a working dictionary with `obj.CreateWorkingMemory(workingRaw)` and bind UI inputs to it so the authoritative data is not mutated directly.
  * For entities with detail tables, prepare working rows with `CreateWorkingDetailTables(workingSubTables)`.
  * If detail rows are managed as a separate entity/manager (such as `RyLibRowEntityMgr` for dish rows), operate on the child manager (`InitializeAsync`, `CreateNewDataObj`, per-row `SaveAsync`, `DeleteDataAsync`)[span_67](start_span)[span_67](end_span)[span_68](start_span)[span_68](end_span)[span_69](start_span)[span_69](end_span)[span_70](start_span)[span_70](end_span).
* **Save (`SaveAsync`)**
  * Pass the updated `workingRaw` (and `workingSubTables`) to `await obj.SaveAsync(...)`.
  * Check `result.Success`; for existing records, call `mgr.SetParent(obj)` if parent relationships need re-evaluation, and refresh the list/grid[span_71](start_span)[span_71](end_span)[span_72](start_span)[span_72](end_span)[span_73](start_span)[span_73](end_span).
* **Close / dispose (`DataCloseAsync` / `DisposeAsync`)**
  * Call `await obj.DataCloseAsync()` when closing or disposing (`DisposeAsync`) to reset edit/lock state, guarding against closing uncommitted new records[span_74](start_span)[span_74](end_span)[span_75](start_span)[span_75](end_span)[span_76](start_span)[span_76](end_span).

### 3. Deletion Flow

* **Delete through the manager (`DeleteDataAsync`)**
  * Call `await mgr.DeleteDataAsync(ids, softDelete)` on the manager.
  * Use `softDelete` (`true` / `false`) to specify logical or physical deletion according to requirements.
  * Inspect `result.Success` and `result.FailedIds`, surface any error messages, and refresh the list/grid[span_77](start_span)[span_77](end_span)[span_78](start_span)[span_78](end_span)[span_79](start_span)[span_79](end_span).

### 4. Implementation Tips and Caveats

* **Do not mutate authoritative data directly**: Bind UI forms to `WorkingRaw` and working detail collections, passing them to `SaveAsync` on commit so failed or cancelled edits do not leave partial changes in memory.
* **Guard against duplicate saves/closes**: Use flags like `_saving` and `_closed` to prevent re-entrant execution during async/DB operations.
* **Design variations across screens/entities**: Depending on the entity, detail rows may be saved together via `WorkingSubTables` or row-by-row via a child manager[span_80](start_span)[span_80](end_span)[span_81](start_span)[span_81](end_span)[span_82](start_span)[span_82](end_span)[span_83](start_span)[span_83](end_span).

---

## 7. Required Modules and Prerequisites (Local Core)

The main modules and prerequisites required to run local CRUD and act as a standalone system core are:

* **Core base classes and attributes**
  * `BaseDataObj.cs` (`BaseDataObj<TKey>`, `IBaseDataObj<TKey>`, `ISharedDataObj<TKey>`)
  * `BaseDataObjMgr.cs` (`BaseDataObjMgr<T, TKey>`, `IBaseDataObjMgr<T, TKey>`, `IsrvBaseDataObjMgr<T, TKey>`, `RecordQuery`, `Condition`)
  * `NxObjsMetaReader.cs` (`NxObjsMetaDataAttribute`, `NxObjsMetaReader`)
* **Schema retrieval provider for standalone usage**
  * `DatabaseSchemaProvider.cs` (`IDatabaseSchemaProvider`, `DatabaseSchemaProvider`): reads table, column, primary key, and foreign key metadata from PostgreSQL and converts it into `ConvertedTableSchema`[span_84](start_span)[span_84](end_span)
* **Entity/manager implementations and shared types**
  * Concrete `BaseDataObj<TKey>` classes decorated with `[NxObjsMetaData]` and concrete `BaseDataObjMgr<T, TKey>` classes (implementing `_GenerateDataID()`)
  * Shared types such as `NxTypeMapper`, `NxOperationResult<TKey>`, `LockStatus`, `NxValidationErrorCode`, `NxOperationErrorCode`, `NxValidator<TKey>`, `ConvertedTableSchema`, `ConvertedColumnInfo`, and `ForeignKeyInfo`
  * `IDbConnection`, Dapper, Npgsql (for schema retrieval), and local database provider(s) such as SQLite[span_85](start_span)[span_85](end_span)[span_86](start_span)[span_86](end_span)[span_87](start_span)[span_87](end_span)[span_88](start_span)[span_88](end_span)
