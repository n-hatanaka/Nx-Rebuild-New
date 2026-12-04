sequenceDiagram
    autonumber
    participant UI as UI / Client
    participant Sync as SyncBaseDataObj / Mgr (Client)
    participant LocalObj as BaseDataObj (Client SQLite)
    participant API as NxDataController (Server API)
    participant SrvObj as BaseDataObj (Server PostgreSQL)

    %% --- 編集開始 ---
    rect rgb(240, 248, 255)
        Note over UI,SrvObj: ① 編集開始パイプライン (DataOpenAsync)
        UI->>Sync: DataOpenAsync()
        Sync->>LocalObj: _Validate(LocalEdit)
        Sync->>API: POST DataOpenLatest (DataID)
        API->>SrvObj: _SetLockAsync() & TblToJson()
        SrvObj-->>API: 最新正本JSON + LockStatus
        API-->>Sync: NxOperationResult (SyncItems, LockStatus)
        Sync->>LocalObj: JsonToTblAsync() → _ReWriteLockInfoAsync() → DataOpenAsync()
        Sync-->>UI: 編集可能状態 (LockStatus)
    end

    %% --- 名称変更 ---
    rect rgb(245, 255, 245)
        Note over UI,SrvObj: ② 名称変更パイプライン (ReNameAsync)
        UI->>Sync: ReNameAsync(newName)
        Sync->>LocalObj: _Validate(Rename)
        Sync->>API: POST ReName/{dataId}/{newName}
        API->>SrvObj: _Validate(Rename) → _SetLockAsync() → ReNameAsync() → _SetUnLockAsync()
        SrvObj-->>API: _UpdatePropertiesFromTblAsync()
        API-->>Sync: NxOperationResult (RawData, UpdateAt)
        Sync->>LocalObj: UpdateRawDataToTbl() (ローカルDB・プロパティ更新)
        Sync-->>UI: NxOperationResult
    end

    %% --- 削除 ---
    rect rgb(255, 245, 245)
        Note over UI,SrvObj: ③ 削除パイプライン (DeleteDataAsync)
        UI->>Sync: DeleteDataAsync(ids, softDelete)
        Sync->>API: POST Delete (ids)
        loop 各 dataId ごとに独立トランザクション
            API->>SrvObj: _Validate(Delete) → _SetLockAsync()
            API->>SrvObj: BeforeDeleteProcess() → _DeleteQueryExecAsync() → AfterDeleteProcess()
        end
        API-->>Sync: NxOperationResult (FailedIds)
        Sync->>LocalObj: 成功分のみ _DeleteQueryExecAsync() (ローカル物理削除)
        Sync-->>UI: NxOperationResult
    end

    %% --- ロック制御・クローズ ---
    rect rgb(255, 250, 240)
        Note over UI,SrvObj: ④ ロック制御 / 編集終了パイプライン (SetLock / SetUnLock / DataCloseAsync)
        UI->>Sync: DataCloseAsync() / SetLockAsync() / SetUnLockAsync()
        Sync->>API: POST SetLockStatus (DataId, doLock)
        API->>SrvObj: _SetLockAsync() または _SetUnLockAsync()
        API-->>Sync: NxOperationResult (LockStatus)
        Sync->>LocalObj: UpdateRawDataToTbl() / DataCloseAsync()
        Sync-->>UI: NxOperationResult
    end

    %% --- 同期・カタログ ---
    rect rgb(248, 245, 255)
        Note over UI,SrvObj: ⑤ 同期・カタログ取得パイプライン (LoadCatalog / SyncData / OnDemand)
        UI->>Sync: LoadCatalog() / SyncData() / SyncOnDemandAsync()
        Sync->>API: GET catalog または GET sync/{refreshedAt}
        API->>SrvObj: DB検索 → 各 obj.TblToJson() でシリアライズ
        API-->>Sync: NxOperationResult (SyncItems, RefreshedAt)
        Sync->>LocalObj: 各アイテムを JsonToTblAsync() でローカルDBへ一括反映
        Sync-->>UI: 完了 (一覧・ツリー構築)
    end
