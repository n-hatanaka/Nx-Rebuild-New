sequenceDiagram
    autonumber
    participant UI as UI / Client
    participant Sync as SyncBaseDataObj / Mgr (Client)
    participant LocalObj as BaseDataObj (Client SQLite)
    participant API as NxDataController (Server API)
    participant SrvObj as BaseDataObj (Server PostgreSQL)

    %% --- Edit Start ---
    rect rgb(240, 248, 255)
        Note over UI,SrvObj: 1. Edit Start Pipeline (DataOpenAsync)
        UI->>Sync: DataOpenAsync()
        Sync->>LocalObj: _Validate(LocalEdit)
        Sync->>API: POST DataOpenLatest (DataID)
        API->>SrvObj: _SetLockAsync() & TblToJson()
        SrvObj-->>API: Latest canonical JSON + LockStatus
        API-->>Sync: NxOperationResult (SyncItems, LockStatus)
        Sync->>LocalObj: JsonToTblAsync() → _ReWriteLockInfoAsync() → DataOpenAsync()
        Sync-->>UI: Editable state (LockStatus)
    end

    %% --- Rename ---
    rect rgb(245, 255, 245)
        Note over UI,SrvObj: 2. Rename Pipeline (ReNameAsync)
        UI->>Sync: ReNameAsync(newName)
        Sync->>LocalObj: _Validate(Rename)
        Sync->>API: POST ReName/{dataId}/{newName}
        API->>SrvObj: _Validate(Rename) → _SetLockAsync() → ReNameAsync() → _SetUnLockAsync()
        SrvObj-->>API: _UpdatePropertiesFromTblAsync()
        API-->>Sync: NxOperationResult (RawData, UpdateAt)
        Sync->>LocalObj: UpdateRawDataToTbl() (Update local DB & properties)
        Sync-->>UI: NxOperationResult
    end

    %% --- Delete ---
    rect rgb(255, 245, 245)
        Note over UI,SrvObj: 3. Delete Pipeline (DeleteDataAsync)
        UI->>Sync: DeleteDataAsync(ids, softDelete)
        Sync->>API: POST Delete (ids)
        loop Independent transaction per dataId
            API->>SrvObj: _Validate(Delete) → _SetLockAsync()
            API->>SrvObj: BeforeDeleteProcess() → _DeleteQueryExecAsync() → AfterDeleteProcess()
        end
        API-->>Sync: NxOperationResult (FailedIds)
        Sync->>LocalObj: Physical delete via _DeleteQueryExecAsync() for succeeded IDs only
        Sync-->>UI: NxOperationResult
    end

    %% --- Lock Control / Close ---
    rect rgb(255, 250, 240)
        Note over UI,SrvObj: 4. Lock Control / Edit End Pipeline (SetLock / SetUnLock / DataCloseAsync)
        UI->>Sync: DataCloseAsync() / SetLockAsync() / SetUnLockAsync()
        Sync->>API: POST SetLockStatus (DataId, doLock)
        API->>SrvObj: _SetLockAsync() or _SetUnLockAsync()
        API-->>Sync: NxOperationResult (LockStatus)
        Sync->>LocalObj: UpdateRawDataToTbl() / DataCloseAsync()
        Sync-->>UI: NxOperationResult
    end

    %% --- Sync & Catalog ---
    rect rgb(248, 245, 255)
        Note over UI,SrvObj: 5. Sync & Catalog Fetch Pipeline (LoadCatalog / SyncData / OnDemand)
        UI->>Sync: LoadCatalog() / SyncData() / SyncOnDemandAsync()
        Sync->>API: GET catalog or GET sync/{refreshedAt}
        API->>SrvObj: DB Query → Serialize each via obj.TblToJson()
        API-->>Sync: NxOperationResult (SyncItems, RefreshedAt)
        Sync->>LocalObj: Batch persist items to local DB via JsonToTblAsync()
        Sync-->>UI: Completed (Build list / tree)
    end
