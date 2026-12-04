# Nx Architecture Manual (Local CRUD Edition)

## 1. Entity Types Supported

In the Nx architecture (`NxRebuild.shared`), you can handle the following three types of entities depending on how data is grouped.

* **Single Record (1 table, 1 record)**
  * A simple entity consisting of a single record in a primary table (no detail tables)
* **Multiple Records (1 entity = a collection of multiple records)**
  * A structure where a collection of multiple base records is treated as "one entity," such as a receipt (header plus multiple line items) or a dish/recipe (dish metadata plus multiple ingredient records)
* **Multiple Tables, Multiple Records**
  * A structure where a single entity spans multiple tables and multiple records (e.g., a dish header plus ingredient details plus preparation step details)[cite: 4]

---

## 2. Entity Structure and Schema Design

When handling an entity that spans multiple records or multiple tables and multiple records, you must design the database schema with **one record in the primary table** as metadata/header information that groups them into a single entity, and **one or more detail records in detail table(s)** as the line/detail data[cite: 4].

### Primary Table (Authoritative Record / Metadata)

This is the parent table that unifies the entity as a whole. System columns are specified via the metadata attribute (`[NxObjsMetaData]`), and other application-specific columns are loaded without special configuration[cite: 4, 5].

* **Key managed items**
  * Entity identification & attributes: ID (`IdCol` / `IdColName`), entity name (`NameCol` / `NameColName`), data type (`DataTypeCol` / `DataType`)
  * Hierarchy management item: parent data ID (`ParentIDCol` / `ParentIDColName`)
    * Used when displaying entity management/lists in a folder tree view in the UI. If the UI does not support or need a tree view, you do not need to set it
  * Tenant boundary: tenant code (`TenantCodeCol`)
  * Update & exclusive lock management: updated timestamp (`UpdateAtCol` / `UpdatedAtCol`), locked timestamp (`LockedAtCol`), locking user (`LockedByCol`)
  * Application-specific data: loaded automatically without special configuration[cite: 4, 5]

### Detail Table (Line Items)

This table holds the detail/line records of an entity. It can hold multiple records for a single entity, and the primary table serves to group these records into one entity. Multiple detail tables are also supported[cite: 4, 5].

* **Required columns**
  * Data ID configured in the primary table (foreign/linking ID to the parent: `IdCol` / `IdColName`)
  * Tenant ID (`TenantCodeCol`)
  * Key(s) uniquely identifying each detail row (defined in `DetailTblPKJson`)
  * Other application-specific data[cite: 4, 5]

---

## 3. Metadata Attribute (`[NxObjsMetaData]`) Configuration

Define the entity structure by applying `[NxObjsMetaData]` to a concrete class inheriting from `BaseDataObj<TKey>` (read in the constructor and mapped to properties/fields such as `primaryTblName`, `DetailTableList`, `W_primaryTblName`, and `W_DetailTblList`)[cite: 4, 5].

| Metadata Attribute Property | `BaseDataObj` Property/Field | Required / Optional | Role |
| :--- | :--- | :--- | :--- |
| `PrimaryTable` | `primaryTblName` | Required | Primary table name |
| `PriTblPKColList` | `_primaryTblPKList` | Required | Array of PK column names for the primary table (supports composite PKs) |
| `IdCol` | `IdColName` | Required | Column name for the entity ID |
| `TenantCodeCol` | `TenantCodeCol` | Required | Column name for the tenant code |
| `NameCol` | `NameColName` | Optional | Column name for the entity name |
| `DataTypeCol` / `DataType` | `DataType` | Optional | Data type (use `DataTypeCol` if a column exists; otherwise use fixed `DataType`) |
| `ParentIDCol` | `ParentIDColName` | Optional | Column name for parent data ID (**set only when the UI displays a folder tree**) |
| `RootName` | - | Optional | Root node name when displaying a folder tree (no root node is created if omitted) |
| `DetailTableList` | `DetailTableList` | Optional | Array of detail table names (multiple allowed) |
| `DetailTblPKJson` | `_detailTblPKList` | Required when details exist | PK definition per detail table (JSON format) |
| `UpdateAtCol` / `LockedAtCol` / `LockedByCol` | `UpdatedAtCol` / `LockedAtCol` / `LockedByCol` | Optional | Column names for updated timestamp, locked timestamp, and locking user |
| `WorkPriTable` / `WorkDtlTblList` | `W_primaryTblName` / `W_DetailTblList` | Optional | Working primary/detail table names (specify the same table names as the authoritative tables if not using separate work tables)[cite: 4, 5]

---

## 4. Manager (`BaseDataObjMgr`) Role and Usage

The manager (`BaseDataObjMgr<T, TKey>`, along with `IBaseDataObjMgr` and `IsrvBaseDataObjMgr`) manages, creates, queries, and deletes collections of entity instances (`BaseDataObj<TKey>`). Individual data operations belong to each `DataObj`, while **collection-level management and list operations belong to the `Mgr`**[cite: 4, 6].

### Key Responsibilities

* **Holding and retrieving entity lists**: Holds loaded objects in `_dataList` (`DataList`) and supports lookup via `Get(id)` and `BuildGetIndex()`
* **Creating and registering new objects**: Creates an instance with initial values, tenant, user, PK/FK, ID, etc. via `CreateNewDataObj(parentID)`, and registers it in the list with parent linking via `InsertNewDataItem(obj)` (`CreateNewFolderAsync` is also provided for creating folders)
* **Conditional querying and retrieval (`RecordQuery`)**: Retrieves records from the database via `InitializeAsync(query)` or `_LoadRecordsAsync(query)`. Tenant boundaries (`TenantCode`) and `ForeignKeys` are automatically included in conditions, and when `PageSize > 0`, `_BuildCountSql` computes the total count and stores it in `query.TotalCount`
* **Specifying structural parents (`ForeignKeys`)**: When handling hierarchical data, set the structural parent (e.g., menu/kondate ID when handling dish items within a menu) in `ForeignKeys`. Configured keys and values are reflected in manager queries, new object creation, and `DataObj`'s `BuildWhere` (when the target table has that column)
* **Parent linking for UI folder trees (`ParentID` / `RootName`)**: When displaying a folder tree in the UI, `SetParent(obj)` / `SetParentAll()` links `ParentDataObj` based on `ParentID` (creating a root node on the client side when `RootName` is specified)
* **Batch deletion, JSON exchange, and copy reception**: Provides sequential deletion with validation via `DeleteDataAsync`, JSON serialization/distribution via `LoadMultipleDataAsJson` / `DistributeJsonDataAsync`, and data reception via `ReceiveDataAsync`[cite: 4, 6]

> **Tip (Filtering on the UI side)**
> Unless the dataset grows extremely large, avoid over-complicating query conditions in SQL or `RecordQuery`; load a reasonable scope from the database and perform final filtering and condition checks by iterating over `Mgr.DataList` on the UI side to keep the implementation simple[cite: 4, 6].

// Example: Iterate over Mgr.DataList to apply fine-grained filtering on the UI side
var filtered = mgr.DataList
    .Where(x => x.DataType == NxDataType.Normal)
    .Where(x => x.DataName.Contains(searchText, StringComparison.OrdinalIgnoreCase))
    .ToList();

### `RecordQuery` Usage Examples and Generated SQL Examples

Pass search conditions, target IDs, sorting, and paging in a `RecordQuery` instance to `InitializeAsync(query)` or `_LoadRecordsAsync(query)`[cite: 4, 6].

#### 1. Basic Usage Example (AND / TargetIds / Sorting / Paging)

var q = new RecordQuery {
    And = new List<Condition> {
        new Condition { Column = "Status", Operator = "=", Value = 1 },
        new Condition { Column = "DeletedAt", Operator = "IS NULL" }
    },
    TargetIds = new List<object> { 101, 102 },
    OrderBy = "Id",
    OrderDesc = false,
    PageIndex = 0,
    PageSize = 50
};

await mgr.InitializeAsync(q);
// When PageSize > 0, _LoadRecordsAsync writes the total count into q.TotalCount
int total = q.TotalCount;

Example SQL generated by `_BuildSql` (assuming `primaryTblName = "recipes"`, `IdColName = "id"`, `TenantCodeCol = "tenant_code"`, and `ForeignKeys = { ["kondate_id"] = 10 }`)[cite: 6]:

SELECT * FROM "recipes"
WHERE 1=1
  AND "tenant_code" = @TenantCode
  AND "kondate_id" = @kondate_id
  AND "id" IN (@id0, @id1)
  AND "Status" = @Status
  AND "DeletedAt" IS NULL
ORDER BY "Id" ASC
LIMIT 50 OFFSET 0

When `PageSize > 0`, `_BuildCountSql` also executes a count query without paging (`SELECT COUNT(*) FROM "recipes" WHERE 1=1 ...`) and stores the result in `query.TotalCount`[cite: 6].

#### 2. Usage Example with `OR` Conditions (OR Across Different Columns)

In `_LoadRecordsAsync`, `foreach (var c in query.Or) param[c.Column] = c.Value;` stores parameters in a dictionary keyed by `Column`[cite: 6]. Because listing multiple values for the same column in `Or` overwrites that parameter key, it is safer to use `Or` across different columns or assign distinct parameter names in a derived class when needed[cite: 6].

// Example: Combine different columns with OR (e.g., CategoryCode = "A" or SubCategoryCode = "B")
var orQuery = new RecordQuery {
    And = new List<Condition> {
        new Condition { Column = "Status", Operator = "=", Value = 1 }
    },
    Or = new List<Condition> {
        new Condition { Column = "CategoryCode", Operator = "=", Value = "A" },
        new Condition { Column = "SubCategoryCode", Operator = "=", Value = "B" }
    },
    OrderBy = "Id",
    OrderDesc = false
};

await mgr.InitializeAsync(orQuery);

Example generated SQL[cite: 6]:

SELECT * FROM "recipes"
WHERE 1=1
  AND "tenant_code" = @TenantCode
  AND "Status" = @Status
  AND ("CategoryCode" = @CategoryCode OR "SubCategoryCode" = @SubCategoryCode)
ORDER BY "Id" ASC

#### 3. Derived Implementation Example for `OR` Search on the Same Column

If you want to search multiple candidate values with `OR` on the same column (e.g., `CategoryCode`), avoid relying on the base `Or` dictionary (`param[c.Column]` overwrite) and override `_BuildSql` in a derived class to emit unique parameter names such as `@or_0` and `@or_1`[cite: 6].

public class CustomRecipeMgr : BaseDataObjMgr<RecipeObj, int> {
    public CustomRecipeMgr(IDbConnection db, Guid tenantCode, Guid currUserID)
        : base(db, tenantCode, currUserID) { }

    public override int _GenerateDataID() => 0; // Implement ID generation logic

    public override string _BuildSql(RecordQuery? q) {
        if (q == null || q.Or.Count <= 1)
            return base._BuildSql(q);

        var copy = new RecordQuery {
            And = q.And,
            Or = new List<Condition>(),
            Keyword = q.Keyword,
            PageIndex = q.PageIndex,
            PageSize = q.PageSize,
            OrderBy = q.OrderBy,
            OrderDesc = q.OrderDesc,
            TargetIds = q.TargetIds
        };

        var baseSql = base._BuildSql(copy);
        var parts = new List<string>();

        for (int i = 0; i < q.Or.Count; i++) {
            var c = q.Or[i];
            ValidateColumn(c.Column);
            var op = c.Operator?.Trim().ToUpperInvariant() ?? "=";
            if (op == "IS NULL" || op == "IS NOT NULL")
                parts.Add($@"""{c.Column}"" {op}");
            else if (c.Value == null && (op == "=" || op == "IS"))
                parts.Add($@"""{c.Column}"" IS NULL");
            else if (c.Value == null && (op == "<>" || op == "!=" || op == "IS NOT"))
                parts.Add($@"""{c.Column}"" IS NOT NULL");
            else
                parts.Add($@"""{c.Column}"" {op} @or_{i}");
        }

        var orClause = $@" AND ({string.Join(" OR ", parts)})";
        var orderIdx = baseSql.IndexOf(" ORDER BY ", StringComparison.Ordinal);
        var limitIdx = baseSql.IndexOf(" LIMIT ", StringComparison.Ordinal);
        var insertPos = orderIdx >= 0 ? orderIdx : (limitIdx >= 0 ? limitIdx : baseSql.Length);
        return baseSql.Insert(insertPos, orClause);
    }
}

#### 4. `Condition` Operators, NULL Handling, and `Keyword` Extension Examples

var nullCondQuery = new RecordQuery {
    And = new List<Condition> {
        // When Value is null and Operator is "=" or "IS", it converts to IS NULL
        new Condition { Column = "ParentId", Operator = "=", Value = null },
        // When Value is null and Operator is "<>", "!=", or "IS NOT", it converts to IS NOT NULL
        new Condition { Column = "Code", Operator = "<>", Value = null },
        // LIKE search (include wildcards in the parameter value)
        new Condition { Column = "Name", Operator = "LIKE", Value = "%curry%" }
    }
};

await mgr.InitializeAsync(nullCondQuery);

Example generated SQL[cite: 6]:

SELECT * FROM "recipes"
WHERE 1=1
  AND "tenant_code" = @TenantCode
  AND "ParentId" IS NULL
  AND "Code" IS NOT NULL
  AND "Name" LIKE @Name

Because the base `_BuildSql` does not translate `Keyword` into SQL conditions, override `_BuildSql` in a derived manager class if you need keyword search[cite: 4, 6].

public class KeywordRecipeMgr : BaseDataObjMgr<RecipeObj, int> {
    public KeywordRecipeMgr(IDbConnection db, Guid tenantCode, Guid currUserID)
        : base(db, tenantCode, currUserID) { }

    public override int _GenerateDataID() => 0; // Implement ID generation logic

    public override string _BuildSql(RecordQuery? q) {
        var sql = base._BuildSql(q);

        if (q != null && !string.IsNullOrWhiteSpace(q.Keyword)) {
            ValidateColumn("Name");
            var kwClause = @" AND ""Name"" LIKE @Keyword";
            var orderIdx = sql.IndexOf(" ORDER BY ", StringComparison.Ordinal);
            var limitIdx = sql.IndexOf(" LIMIT ", StringComparison.Ordinal);
            var insertPos = orderIdx >= 0 ? orderIdx : (limitIdx >= 0 ? limitIdx : sql.Length);
            sql = sql.Insert(insertPos, kwClause);
        }

        return sql;
    }
}

* **Caveats (Validation, SQL injection safeguards, and implementation behavior)**
  * `Condition.Column` rejects null, empty, or whitespace-containing names, and `Operator` is validated against an allow-list (`=`, `<>`, `>`, `<`, `>=`, `<=`, `LIKE`, `IS`, `IS NOT`, `IS NULL`, `IS NOT NULL`)
  * `FormatCondition` and `OrderBy` in `_BuildSql` call `ValidateColumn`, throwing `ArgumentException` if a column does not exist in `NxTypeMapper.HasColumn(_priymaryTableName, column)`
  * When specifying the same column multiple times in `RecordQuery.Or`, `_LoadRecordsAsync` assigns `param[c.Column] = c.Value`, so take care with how conditions and parameters are structured if multiple `OR` values target the same column[cite: 6]

### Basic Usage Flow

1. **Instantiate**: Create a derived manager by passing `DBcon`, `TenantCode`, and `CurrentUserID` (the constructor reads `[NxObjsMetaData]`).
2. **Set filter/context keys (if needed)**: Set `ForeignKeys` (e.g., `["kondate_id"] = kondateId`) when there is a structural parent, and set `PrimaryPKDict` when there are fixed PK columns.
3. **Initialize and load**: Call `await mgr.InitializeAsync(query);` to load records (do not access the database inside the constructor).
4. **Operate**: Retrieve target entities from `mgr.DataList` or `mgr.Get(id)` to edit/save, create new ones via `mgr.CreateNewDataObj(...)`, or delete via `mgr.DeleteDataAsync(...)`[cite: 4, 6].

---

## 5. Basic Local CRUD Operations and Guidelines

With this foundation in place, the architecture can be used as the **core for local data CRUD and standalone system development**. Even when sync wrappers are added later, the UI primarily relies on these same CRUD methods[cite: 4].

### Basic Operation Flow

* **Loading lists and data**
  * Instantiate the manager, configure `ForeignKeys` or `RecordQuery` as needed, and call `await mgr.InitializeAsync(query)`
  * Reference loaded entities through `mgr.DataList` or `mgr.Get(id)`
* **Creating and saving**
  * Create a new object with `mgr.CreateNewDataObj(parentID)`
  * Considering the possibility that stale data from previously deleted IDs may remain in the working tables (`W_primaryTblName` / `W_DetailTblList`), calling `await obj.DataOpenAsync()` after ID, PK, and FK values are set clears and cleans up stale working data internally so you can start from a clean state
  * Create a working dictionary (working memory) via `obj.CreateWorkingMemory(workingRaw)`, populate values, and save via `await obj.SaveAsync(workingRaw)`
  * Once creation is confirmed, register the object in the manager's list via `mgr.InsertNewDataItem(obj)`
* **Editing and saving existing data**
  * Call `await obj.DataOpenAsync()` when starting edit (preparing working tables `W_primaryTblName` / `W_DetailTblList` if used), save changes via `await obj.SaveAsync(workingRaw)`, and call `await obj.DataCloseAsync()` when closing
* **Deleting**
  * Call `await mgr.DeleteDataAsync(ids, softDelete: false)` on the manager[cite: 4, 5, 6]

### Key Implementation Guidelines

* **Access via interfaces**
  * When operating on objects or managers, depend on interfaces (`IBaseDataObj<TKey>`, `IBaseDataObjMgr<T, TKey>`, and entity/manager-specific interfaces) rather than concrete classes whenever possible
* **Avoid calling underscore-prefixed (`_`) methods directly**
  * Several internal methods that would ideally be `protected` are `public` so communication/sync wrapper classes can invoke them
  * Avoid calling `_`-prefixed methods (such as `_SetProperties`, `_RemoveFromList`, `_LoadRecordsAsync`, `_BuildSql`) directly from regular application or UI code; use standard public methods and interfaces instead[cite: 4, 5, 6]

---

## 6. Entity Creation, Editing, Saving, and Deletion Flow

In local data scenarios, the entity lifecycle is driven by combining `DataObj` and `Mgr`. Exact steps vary slightly by screen and entity design, but the standard flows are as follows[cite: 4].

### 1. Creation Flow

Creation generally follows either "open edit screen and then save" or "save temporarily to a working area first and then open edit screen." For entities that use working tables (`primaryTblName != W_primaryTblName`), even if stale data from previously deleted IDs remains in the working tables, calling `await obj.DataOpenAsync()` after `CreateNewDataObj` sets the ID, PK, and FK values invokes `_DeleteWorksAsync()` internally to clean up stale working data so you can start from a clean state[cite: 4, 5, 6].

* **Standard pattern (`CreateNewDataObj` -> `DataOpenAsync` -> edit -> `SaveAsync` -> `InsertNewDataItem`)**
  * The list view opens the edit screen with a new ID (such as `0` or `Guid.Empty`) and `ParentID`
  * The edit screen instantiates a new entity via `mgr.CreateNewDataObj(parentID)`
  * Call `await obj.DataOpenAsync()` (when working tables exist, stale data is deleted/initialized; because `BuildWhere` references `PrimaryPKDict` and `ForeignKeys`, call this after ID, PK, and FK values are set)
  * Prepare working memory via `obj.CreateWorkingMemory(workingRaw)` (and `obj.CreateWorkingDetailTables(workingSubTables)` if detail tables are used) and set input values
  * Save with `await obj.SaveAsync(workingRaw, workingSubTables)`, and upon success register the object (and parent link) in the manager via `mgr.InsertNewDataItem(obj)`
* **Pre-save to working table pattern (as seen in dish editing)**
  * After creating an instance with `CreateNewDataObj` and preparing the working area with `await obj.DataOpenAsync()`, some implementations temporarily persist to a working table via `SaveWorkingAsync` before full editing and final `SaveAsync`, using flags such as `_committed` to prevent duplicate registration and manage `DataCloseAsync` behavior[cite: 4, 5]

### 2. Editing and Saving Existing Data

* **Begin edit (`DataOpenAsync`)**
  * When editing an existing entity, call `await obj.DataOpenAsync()` first (if working tables `W_primaryTblName` / `W_DetailTblList` are used, working data is initialized/copied and edit/lock state is prepared)
* **Populate working memory and edit**
  * Copy authoritative data (`_rawData`) into a working dictionary with `obj.CreateWorkingMemory(workingRaw)` and bind UI inputs to it so the authoritative data is not mutated directly
  * For entities with detail tables, prepare working rows (`DetailTables`) with `obj.CreateWorkingDetailTables(workingSubTables)`
  * If detail rows are managed as a separate entity/manager (such as `RyLibRowEntityMgr` for dish rows), operate on the child manager (`InitializeAsync`, `CreateNewDataObj`, per-row `SaveAsync`, `DeleteDataAsync`)
* **Save (`SaveAsync`)**
  * Pass the updated `workingRaw` (and `workingSubTables`) to `await obj.SaveAsync(...)`
  * Check `result.Success`; for existing records, call `mgr.SetParent(obj)` if parent relationships need re-evaluation, and refresh the list/grid
* **Close / dispose (`DataCloseAsync` / `DisposeAsync`)**
  * Call `await obj.DataCloseAsync()` when closing or disposing (`DisposeAsync`) to reset the `Opened` flag and lock state, guarding against closing uncommitted new records[cite: 4, 5]

### 3. Deletion Flow

* **Delete through the manager (`DeleteDataAsync`)**
  * Call `await mgr.DeleteDataAsync(ids, softDelete)` on the manager
  * Use `softDelete` (`true` / `false`) to specify logical or physical deletion according to requirements
  * Inspect `result.Success` and `result.FailedIds`, surface any error messages, and refresh the list/grid[cite: 4, 6]

### 4. Implementation Tips and Caveats

* **Do not mutate authoritative data directly**: Bind UI forms to `workingRaw` and working detail collections, passing them to `SaveAsync` on commit so failed or cancelled edits do not leave partial changes in authoritative state (`_rawData` / `DetailTables`)
* **Guard against duplicate saves/closes**: Use flags like `_saving` and `_closed` to prevent re-entrant execution during async/DB operations
* **Design variations across screens/entities**: Depending on the entity, detail rows may be saved together via `workingSubTables` or row-by-row via a child manager[cite: 4, 5]

---

## 7. Required Modules and Prerequisites (Local Core)

The main modules and prerequisites required to run local CRUD and act as a standalone system core are:

* **Core base classes and attributes**
  * `BaseDataObj.cs` (`BaseDataObj<TKey>`, `IBaseDataObj<TKey>`, `ISharedDataObj<TKey>`)
  * `BaseDataObjMgr.cs` (`BaseDataObjMgr<T, TKey>`, `IBaseDataObjMgr<T, TKey>`, `IsrvBaseDataObjMgr<T, TKey>`, `RecordQuery`, `Condition`)
  * `NxObjsMetaReader.cs` (`NxObjsMetaDataAttribute`, `NxObjsMetaReader`)
* **Schema retrieval provider for standalone usage**
  * `DatabaseSchemaProvider.cs` (`IDatabaseSchemaProvider`, `DatabaseSchemaProvider`): reads table, column, primary key, and foreign key metadata from PostgreSQL and converts it into `ConvertedTableSchema`
* **Entity/manager implementations and shared types**
  * Concrete `BaseDataObj<TKey>` classes decorated with `[NxObjsMetaData]` and concrete `BaseDataObjMgr<T, TKey>` classes (implementing `_GenerateDataID()`)
  * Shared types such as `NxTypeMapper`, `NxOperationResult<TKey>`, `LockStatus`, `NxValidationErrorCode`, `NxOperationErrorCode`, `NxValidator<TKey>`, `ConvertedTableSchema`, `ConvertedColumnInfo`, and `ForeignKeyInfo`
  * `IDbConnection`, Dapper, Npgsql (for schema retrieval), and local database provider(s) such as SQLite[cite: 4, 5, 6]