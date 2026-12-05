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
    Note over Sync: NxSyncControl.PauseAsync() (自動同期を一時停止)
    Note over Sync,LocalObj: BeginTransaction (ローカル)

    Sync->>LocalObj: EnsureIDForSave() / _SyncAndDeleteWorkingDetailsAsync()
    Sync->>LocalObj: SaveWorkingAsync() → SaveQueryExec() (ワーク→正本へローカル先行保存)
    LocalObj-->>Sync: TblToJson(newID, tran) (確定したローカルDBからJSON抽出)

    Sync->>API: POST Save/{sendId}?branch={true|false} (postJson)
    API->>SrvObj: JSON検証 & _Validate(Save) & _SetLockAsync()
    alt 既存データ競合 かつ branch == false
        API-->>Sync: BadRequest (LockedByOther / 分岐不可)
        Note over Sync,LocalObj: Rollback (ローカル)
        Sync-->>UI: NxOperationResult (Success = false)
    else 正常保存 または 競合分岐(branch == true)
        opt 既存データ競合 かつ branch == true (SaveBranched = true)
            API->>SrvObj: 新規Obj切替 & EnsureIDForSave() (新ID採番・明細FKはJsonToTblAsync側で上書き)
        end
        Note over API,SrvObj: BeginTransaction (サーバー)
        API->>SrvObj: _tenantCode強制 & BeforeSaveProcess()
        API->>SrvObj: JsonToTblAsync(saveJson) (既存明細削除＋DB反映)
        API->>SrvObj: _ReWriteLockInfoAsync() (ロック更新・延命)
        API->>SrvObj: AfterSaveProcess()
        Note over API,SrvObj: Commit (サーバー ※コミット後再取得なし)
        API-->>Sync: NxOperationResult (RawData, NewID, DataBranched)

        Sync->>LocalObj: ApplyWorkingToRaw() & _UpdateDetailIDExec() & UpdateRawDataToTbl()
        Sync->>LocalObj: _UpdatePropertiesFromTblAsync() & CreateWorkingMemory()
        Note over Sync,LocalObj: Commit (ローカル確定 ※失敗時は全ロールバック)
        Sync->>LocalObj: _UpdatePropertiesFromTblAsync()
        Note over Sync: PauseAsync 解除

        opt DataBranched == true かつ OnDataBranchedAsync 登録済
            Sync->>Mgr: OnDataBranchedAsync(sendId) → RestoreBranchedSourceAsync(sendId)
            Mgr->>API: SyncOnDemandAsync([sendId]) → GET sync/{minValue}?ids={sendId}
            API-->>Mgr: サーバー正本スナップショット
            Mgr->>LocalObj: JsonToTblAsync() / 新規TSync生成 & SetParentAll() & DataChanged
        end

        Sync-->>UI: NxOperationResult
    end