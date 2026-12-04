sequenceDiagram
    autonumber
    participant UI as UI / Client
    participant Sync as SyncBaseDataObj (Client)
    participant LocalObj as BaseDataObj (Client SQLite)
    participant API as NxDataController (Server API)
    participant SrvObj as BaseDataObj (Server PostgreSQL)

    UI->>Sync: SaveAsync(workingRaw, subTables)
    Note over Sync: NxSyncControl.PauseAsync() (Pause background sync)
    Note over Sync,LocalObj: BeginTransaction (Local)

    Sync->>LocalObj: EnsureIDForSave() / _SyncAndDeleteWorkingDetailsAsync()
    Sync->>LocalObj: SaveWorkingAsync() → SaveQueryExec() (Stage work to local canonical)
    LocalObj-->>Sync: TblToJson() (Extract JSON from staged local DB)

    Sync->>API: POST Save/{dataId} (postJson)
    API->>SrvObj: _Validate(Save) & _SetLockAsync() (Mint new ID on conflict)
    Note over API,SrvObj: BeginTransaction (Server)
    API->>SrvObj: _DeleteDetailQueryExecAsync() & BeforeSaveProcess()
    API->>SrvObj: JsonToTblAsync(SaveJson) (Persist to DB via identical engine)
    API->>SrvObj: _ReWriteLockInfoAsync() (Re-write & extend lock overwritten by JSON)
    API->>SrvObj: AfterSaveProcess()
    Note over API,SrvObj: Commit (Server)
    SrvObj-->>API: _UpdatePropertiesFromTblAsync()
    API-->>Sync: NxOperationResult (RawData, NewID, DataBranched)

    Sync->>LocalObj: _UpdateDetailIDExec() & UpdateRawDataToTbl() (Apply server canonical)
    Sync->>LocalObj: _UpdatePropertiesFromTblAsync() & CreateWorkingMemory()
    Note over Sync,LocalObj: Commit (Local finalized *Rollback all on failure)
    Sync-->>UI: NxOperationResult
