
```markdown
```mermaid
sequenceDiagram
    autonumber
    participant UI as UI / Client
    participant Sync as SyncBaseDataObj (Client)
    participant Mgr as SyncBaseDataObjMgr (Client)
    participant LocalObj as BaseDataObj (Client SQLite)
    participant API as NxDataController (Server API)
    participant SrvObj as BaseDataObj (Server PostgreSQL)

    UI->>Sync: SaveAsync(workingRaw, subTables) / SaveNoBranchAsync(workingRaw, subTables)
    Note over Sync: NxSyncControl.PauseAsync() (Pause background sync)
    Note over Sync,LocalObj: BeginTransaction (Local)

    Sync->>LocalObj: EnsureIDForSave() / _SyncAndDeleteWorkingDetailsAsync()
    Sync->>LocalObj: SaveWorkingAsync() → SaveQueryExec() (Stage work to local canonical)
    LocalObj-->>Sync: TblToJson(newID, tran) (Extract JSON from staged local DB)

    Sync->>API: POST Save/{sendId}?branch={true|false} (postJson)
    API->>SrvObj: Parse/validate JSON & _Validate(Save) & _SetLockAsync()
    alt Existing record conflict AND branch == false
        API-->>Sync: BadRequest (LockedByOther / Branching disabled)
        Note over Sync,LocalObj: Rollback (Local)
        Sync-->>UI: NxOperationResult (Success = false)
    else Normal save OR conflict branch (branch == true)
        opt Existing record conflict AND branch == true (SaveBranched = true)
            API->>SrvObj: Switch to new Obj & EnsureIDForSave() (Mint new ID; detail FKs overwritten in JsonToTblAsync)
        end
        Note over API,SrvObj: BeginTransaction (Server)
        API->>SrvObj: Enforce _tenantCode & BeforeSaveProcess()
        API->>SrvObj: JsonToTblAsync(saveJson) (Delete existing details & persist to DB)
        API->>SrvObj: _ReWriteLockInfoAsync() (Update/extend lock metadata)
        API->>SrvObj: AfterSaveProcess()
        Note over API,SrvObj: Commit (Server *No post-commit re-query)
        API-->>Sync: NxOperationResult (RawData, NewID, DataBranched)

        Sync->>LocalObj: ApplyWorkingToRaw() & _UpdateDetailIDExec() & UpdateRawDataToTbl()
        Sync->>LocalObj: _UpdatePropertiesFromTblAsync() & CreateWorkingMemory()
        Note over Sync,LocalObj: Commit (Local finalized *Rollback all on failure)
        Sync->>LocalObj: _UpdatePropertiesFromTblAsync()
        Note over Sync: Release PauseAsync

        opt DataBranched == true AND OnDataBranchedAsync registered
            Sync->>Mgr: OnDataBranchedAsync(sendId) → RestoreBranchedSourceAsync(sendId)
            Mgr->>API: SyncOnDemandAsync([sendId]) → GET sync/{minValue}?ids={sendId}
            API-->>Mgr: Canonical server snapshot
            Mgr->>LocalObj: JsonToTblAsync() / new TSync & SetParentAll() & DataChanged
        end

        Sync-->>UI: NxOperationResult
    end

```