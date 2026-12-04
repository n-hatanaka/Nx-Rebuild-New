sequenceDiagram
    autonumber
    participant UI as UI / Client
    participant Sync as SyncBaseDataObj (Client)
    participant LocalObj as BaseDataObj (Client SQLite)
    participant API as NxDataController (Server API)
    participant SrvObj as BaseDataObj (Server PostgreSQL)

    UI->>Sync: SaveAsync(workingRaw, subTables)
    Note over Sync: NxSyncControl.PauseAsync() (自動同期を一時停止)
    Note over Sync,LocalObj: BeginTransaction (ローカル)

    Sync->>LocalObj: EnsureIDForSave() / _SyncAndDeleteWorkingDetailsAsync()
    Sync->>LocalObj: SaveWorkingAsync() → SaveQueryExec() (ワーク→正本へ仮確定)
    LocalObj-->>Sync: TblToJson() (確定したローカルDBからJSON抽出)

    Sync->>API: POST Save/{dataId} (postJson)
    API->>SrvObj: _Validate(Save) & _SetLockAsync() (競合時は新規ID採番)
    Note over API,SrvObj: BeginTransaction (サーバー)
    API->>SrvObj: _DeleteDetailQueryExecAsync() & BeforeSaveProcess()
    API->>SrvObj: JsonToTblAsync(SaveJson) (クライアントと同じエンジンでDB反映)
    API->>SrvObj: _ReWriteLockInfoAsync() (JSON上書き分のロックを再書込・延命)
    API->>SrvObj: AfterSaveProcess()
    Note over API,SrvObj: Commit (サーバー)
    SrvObj-->>API: _UpdatePropertiesFromTblAsync()
    API-->>Sync: NxOperationResult (RawData, NewID, DataBranched)

    Sync->>LocalObj: _UpdateDetailIDExec() & UpdateRawDataToTbl() (サーバー正本を反映)
    Sync->>LocalObj: _UpdatePropertiesFromTblAsync() & CreateWorkingMemory()
    Note over Sync,LocalObj: Commit (ローカル確定 ※失敗時は全ロールバック)
    Sync-->>UI: NxOperationResult
