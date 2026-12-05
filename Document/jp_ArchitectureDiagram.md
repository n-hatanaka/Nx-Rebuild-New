flowchart TB
    %% スタイル定義
    classDef shared fill:#e1f5fe,stroke:#0288d1,stroke-width:2px,color:#01579b
    classDef server fill:#f3e5f5,stroke:#7b1fa2,stroke-width:2px,color:#4a148c
    classDef client fill:#e8f5e9,stroke:#388e3c,stroke-width:2px,color:#1b5e20
    classDef db fill:#fff3e0,stroke:#f57c00,stroke-width:2px,color:#e65100
    classDef ui fill:#f5f5f5,stroke:#616161,stroke-width:1px,color:#212121

    %% 1. サーバー層
    subgraph ServerSide ["サーバー層 (ASP.NET Core / NexusAPI)"]
        API["NxDataController<T, TKey><br/>(認証・テナント境界強制・排他ロック・競合分岐)"]:::server
        SrvMgr["IsrvBaseDataObjMgr<br/>(サーバー側マネージャー)"]:::server
        PG[("PostgreSQL<br/>(正本 DB)")]:::db
    end

    %% 2. 共有コア層（最重要）
    subgraph SharedCore ["共有コア層 : NxRebuild.shared (UI・環境非依存)"]
        direction LR
        Meta["[NxObjsMetaData]<br/>メタデータ属性定義"]:::shared
        BaseObj["BaseDataObj<TKey> / BaseDataObjMgr<br/>(CRUDエンジン・動的SQL・検証・JSON変換)"]:::shared
        Mapper["NxTypeMapper<br/>(DB/JSON/C# 型の完全正本化)"]:::shared
        Meta --- BaseObj --- Mapper
    end

    %% 3. クライアント層（マルチUI展開）
    subgraph ClientSide ["クライアント層 (あらゆる .NET 環境で同一コードが動作)"]
        
        %% 同期エンジン（共通）
        subgraph SyncEngine ["同期・ローカル永続化エンジン (UI非依存)"]
            SyncObj["SyncBaseDataObj / SyncBaseDataObjMgr<br/>(差分・分割・オンデマンド同期 / NxSyncControl)"]:::client
            LocalDB[("ローカル DB (SQLite / In-Memory)<br/>clientごとの正史タイムライン")]:::db
            SyncObj <--> LocalDB
        end

        %% マルチUIの展開先
        subgraph ClientApplications ["UI クライアントアプリケーション (差し替え・並列展開可能)"]
            direction LR
            UI_WASM["Blazor WASM<br/>(MudBlazor / MDI・D&D)"]:::ui
            UI_Desktop["デスクトップアプリ<br/>(WPF / WinUI / MAUI / Avalonia)"]:::ui
            UI_Batch["コンソール / バッチ / テスト<br/>(ヘッドレス実行)"]:::ui
        end

        UI_WASM <-->|"IBaseDataObj<TKey><br/>(インターフェース経由)"| SyncObj
        UI_Desktop <-->|"IBaseDataObj<TKey><br/>(インターフェース経由)"| SyncObj
        UI_Batch <-->|"IBaseDataObj<TKey><br/>(インターフェース経由)"| SyncObj
    end

    %% 層間の接続（同型化）
    SharedCore ==>|"同一クラス・同一スキーマを継承"| ServerSide
    SharedCore ==>|"同一クラス・同一スキーマを内包"| SyncEngine

    API <--> SrvMgr
    SrvMgr <-->|"Dapper + Npgsql"| PG
    SyncObj <==>|"NexusAPI (JSON Snapshot Protocol)<br/>sync / Save / DataOpenLatest"| API
