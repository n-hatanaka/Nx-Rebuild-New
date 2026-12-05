flowchart TB
    %% Style Definitions
    classDef shared fill:#e1f5fe,stroke:#0288d1,stroke-width:2px,color:#01579b
    classDef server fill:#f3e5f5,stroke:#7b1fa2,stroke-width:2px,color:#4a148c
    classDef client fill:#e8f5e9,stroke:#388e3c,stroke-width:2px,color:#1b5e20
    classDef db fill:#fff3e0,stroke:#f57c00,stroke-width:2px,color:#e65100
    classDef ui fill:#f5f5f5,stroke:#616161,stroke-width:1px,color:#212121

    %% 1. Server Layer
    subgraph ServerSide ["Server Layer (ASP.NET Core / NexusAPI)"]
        API["NxDataController<T, TKey><br/>(Authentication, Tenant Boundary Enforcement,<br/>Lock Management, Conflict Branching)"]:::server
        SrvMgr["IsrvBaseDataObjMgr<br/>(Server-side Manager)"]:::server
        PG[("PostgreSQL<br/>(Source-of-Truth Database)")]:::db
    end

    %% 2. Shared Core Layer
    subgraph SharedCore ["Shared Core Layer : NxRebuild.shared (UI & Environment Independent)"]
        direction LR
        Meta["[NxObjsMetaData]<br/>Metadata Attribute Definitions"]:::shared
        BaseObj["BaseDataObj<TKey> / BaseDataObjMgr<br/>(CRUD Engine, Dynamic SQL,<br/>Validation, JSON Transformation)"]:::shared
        Mapper["NxTypeMapper<br/>(Canonical Mapping of DB / JSON / C# Types)"]:::shared
        Meta --- BaseObj --- Mapper
    end

    %% 3. Client Layer
    subgraph ClientSide ["Client Layer (Identical Code Across Any .NET Runtime)"]

        %% Sync Engine
        subgraph SyncEngine ["Synchronization & Local Persistence Engine (UI Independent)"]
            SyncObj["SyncBaseDataObj / SyncBaseDataObjMgr<br/>(Differential Sync, Partial Sync,<br/>On-Demand Sync / NxSyncControl)"]:::client
            LocalDB[("Local Database (SQLite / In-Memory)<br/>Client Timeline of Truth")]:::db
            SyncObj <--> LocalDB
        end

        %% Client Applications
        subgraph ClientApplications ["Client Applications (Replaceable & Parallel Deployments)"]
            direction LR
            UI_WASM["Blazor WASM<br/>(MudBlazor / MDI / Drag & Drop)"]:::ui
            UI_Desktop["Desktop Applications<br/>(WPF / WinUI / MAUI / Avalonia)"]:::ui
            UI_Batch["Console / Batch / Testing<br/>(Headless Execution)"]:::ui
        end

        UI_WASM <-->|"IBaseDataObj<TKey><br/>(via Interface)"| SyncObj
        UI_Desktop <-->|"IBaseDataObj<TKey><br/>(via Interface)"| SyncObj
        UI_Batch <-->|"IBaseDataObj<TKey><br/>(via Interface)"| SyncObj
    end

    %% Layer Connections
    SharedCore ==>|"Same Classes & Schemas Inherited"| ServerSide
    SharedCore ==>|"Same Classes & Schemas Embedded"| SyncEngine

    API <--> SrvMgr
    SrvMgr <-->|"Dapper + Npgsql"| PG
    SyncObj <==>|"NexusAPI (JSON Snapshot Protocol)<br/>sync / Save / DataOpenLatest"| API
