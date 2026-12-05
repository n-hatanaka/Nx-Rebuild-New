%%{init: {'theme': 'base', 'themeVariables': { 'background': '#ffffff', 'primaryTextColor': '#000000', 'lineColor': '#333333' }, 'flowchart': {'curve': 'linear', 'nodeSpacing': 35, 'rankSpacing': 45}}}%%
flowchart TB
    classDef shared fill:#e1f5fe,stroke:#0288d1,stroke-width:2px,color:#01579b
    classDef server fill:#f3e5f5,stroke:#7b1fa2,stroke-width:2px,color:#4a148c
    classDef client fill:#e8f5e9,stroke:#388e3c,stroke-width:2px,color:#1b5e20
    classDef db fill:#fff3e0,stroke:#f57c00,stroke-width:2px,color:#e65100
    classDef ui fill:#f5f5f5,stroke:#616161,stroke-width:1px,color:#212121
    classDef iface fill:#fffde7,stroke:#fbc02d,stroke-width:2px,color:#f57f17

    %% 1. 共有コア定義（最上段）
    subgraph SharedCore ["共有コア定義 : NxRebuild.shared (UI・環境非依存)"]
        direction LR
        Meta["[NxObjsMetaData]<br/>メタデータ属性定義"]:::shared
        BaseObj["BaseDataObj / BaseDataObjMgr<br/>(CRUDエンジン・動的SQL・検証・JSON変換)"]:::shared
        Mapper["NxTypeMapper<br/>(DB/JSON/C# 型の完全正本化)"]:::shared
        Meta --- BaseObj --- Mapper
    end

    %% 2. サーバー層とクライアント層（左右並列）
    subgraph RuntimeEnv ["同型実行環境 (Isomorphic Runtime Environments)"]
        direction LR

        %% 左側：サーバー層
        subgraph ServerSide ["サーバー層 (ASP.NET Core / NexusAPI)"]
            direction TB
            API["NxDataController<br/>(認証・テナント境界強制・排他ロック・競合分岐)"]:::server
            SrvBase["BaseDataObj / BaseDataObjMgr<br/>(サーバー実体 / IsrvBaseDataObjMgr経由)"]:::shared
            PG[("PostgreSQL<br/>(正本 DB)")]:::db

            API <--> SrvBase
            SrvBase <-->|"Dapper + Npgsql"| PG
        end

        %% 右側：クライアント層（Syncあり・なしの枝分かれ構造）
        subgraph ClientSide ["クライアント層 (あらゆる .NET 環境で同一コードが動作)"]
            direction TB

            subgraph ClientApplications ["UI クライアントアプリケーション (差し替え・並列展開可能)"]
                direction LR
                UI_WASM["Blazor WASM<br/>(MudBlazor / MDI・D&D)"]:::ui
                UI_Desktop["デスクトップアプリ<br/>(WPF / WinUI / MAUI / Avalonia)"]:::ui
                UI_Batch["コンソール / バッチ / テスト<br/>(ヘッドレス実行)"]:::ui
            end

            IBase["IBaseDataObj / IBaseDataObjMgr<br/>(UI抽象化・同型インターフェース)"]:::iface

            SyncObj["SyncBaseDataObj / SyncBaseDataObjMgr<br/>(同期ラッパー : 差分・分割・オンデマンド同期)"]:::client

            ClientCore["クライアント側コア実体<br/>{ [NxObjsMetaData] + BaseDataObj + NxTypeMapper }"]:::shared

            LocalDB[("ローカル DB (SQLite / In-Memory)<br/>clientごとの正史タイムライン")]:::db

            %% UIからインターフェースへ
            ClientApplications <--> IBase

            %% 分岐1：Syncを挟むルート
            IBase <-->|"同期あり (Cloud Sync)"| SyncObj
            SyncObj <-->|"内包・委譲 (Wraps)"| ClientCore

            %% 分岐2：Syncを挟まない直通ルート
            IBase <-->|"同期なし (Local-Only)"| ClientCore

            %% コアからSQLiteへ
            ClientCore <-->|"Dapper + SQLite"| LocalDB
        end
    end

    %% 共有コアからの設計図リンク
    SharedCore -.->|"同型実装"| SrvBase
    SharedCore -.->|"同型実装"| ClientCore

    %% サーバー・クライアント間の同期通信
    API <==>|"NexusAPI (JSON Snapshot Protocol)<br/>sync / Save / DataOpenLatest"| SyncObj
