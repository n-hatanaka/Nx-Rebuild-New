%%{init: {'theme': 'base', 'themeVariables': { 'background': '#ffffff', 'primaryTextColor': '#000000', 'lineColor': '#333333' }, 'flowchart': {'curve': 'linear', 'nodeSpacing': 35, 'rankSpacing': 45}}}%%
flowchart TB
    classDef shared fill:#e1f5fe,stroke:#0288d1,stroke-width:2px,color:#01579b
    classDef server fill:#f3e5f5,stroke:#7b1fa2,stroke-width:2px,color:#4a148c
    classDef client fill:#e8f5e9,stroke:#388e3c,stroke-width:2px,color:#1b5e20
    classDef db fill:#fff3e0,stroke:#f57c00,stroke-width:2px,color:#e65100
    classDef ui fill:#f5f5f5,stroke:#616161,stroke-width:1px,color:#212121
    classDef iface fill:#fffde7,stroke:#fbc02d,stroke-width:2px,color:#f57f17

    %% 1. Shared Core Definition (Top)
    subgraph SharedCore ["Shared Core Definition : NxRebuild.shared (UI & Runtime Independent)"]
        direction LR
        Meta["[NxObjsMetaData]<br/>Metadata Attributes"]:::shared
        BaseObj["BaseDataObj / BaseDataObjMgr<br/>(CRUD, Dynamic SQL, Validation, JSON)"]:::shared
        Mapper["NxTypeMapper<br/>(Canonical Type Mapping)"]:::shared
        Meta --- BaseObj --- Mapper
    end

    %% 2. Server & Client Runtime Environments
    subgraph RuntimeEnv ["Isomorphic Runtime Environments"]
        direction LR

        %% Left: Server Layer
        subgraph ServerSide ["Server Layer (ASP.NET Core / NexusAPI)"]
            direction TB
            API["NxDataController<br/>(Auth, Tenant Force, Lock, Branching)"]:::server
            SrvBase["BaseDataObj / BaseDataObjMgr<br/>(Server Instance via IsrvBaseDataObjMgr)"]:::shared
            PG[("PostgreSQL<br/>(Source-of-Truth DB)")]:::db

            API <--> SrvBase
            SrvBase <-->|"Dapper + Npgsql"| PG
        end

        %% Right: Client Layer (With & Without Sync Branching)
        subgraph ClientSide ["Client Layer (Any .NET Runtime)"]
            direction TB

            subgraph ClientApplications ["Client Applications (Replaceable UI)"]
                direction LR
                UI_WASM["Blazor WASM<br/>(MudBlazor / MDI)"]:::ui
                UI_Desktop["Desktop Apps<br/>(WPF / MAUI / Avalonia)"]:::ui
                UI_Batch["Console / Batch<br/>(Headless)"]:::ui
            end

            IBase["IBaseDataObj / IBaseDataObjMgr<br/>(Isomorphic UI Abstraction Interface)"]:::iface

            SyncObj["SyncBaseDataObj / SyncBaseDataObjMgr<br/>(Optional Sync Wrapper : Diff / Chunk / On-Demand)"]:::client

            ClientCore["Client Core Instance<br/>{ [NxObjsMetaData] + BaseDataObj + NxTypeMapper }"]:::shared

            LocalDB[("Local DB (SQLite / In-Memory)<br/>Client Timeline of Truth")]:::db

            %% UI to Interface
            ClientApplications <--> IBase

            %% Branch 1: With Sync
            IBase <-->|"With Sync"| SyncObj
            SyncObj <-->|"Wraps / Delegates"| ClientCore

            %% Branch 2: Direct Local (Without Sync)
            IBase <-->|"Direct (Local-Only)"| ClientCore

            %% Core to SQLite
            ClientCore <-->|"Dapper + SQLite"| LocalDB
        end
    end

    %% Shared Core Blueprint Connections
    SharedCore -.->|"Blueprint"| SrvBase
    SharedCore -.->|"Blueprint"| ClientCore

    %% Server-Client Sync Connection
    API <==>|"NexusAPI (JSON Snapshot)<br/>sync / Save / DataOpenLatest"| SyncObj
