
https://github.com/user-attachments/assets/8878a9d4-3bb7-4669-9973-e382f1094718

> ブラウザ上のMDIウィンドウ間でエンティティをコピーする実動作デモ。UIからCRUDと同期ロジックを分離し、
> インメモリSQLiteとPostgreSQLを連携させています。非同期(クライアント完結)データを抱える画面間と、
> 同期（サーバー）データを抱える画面間でUIはその違いを意識せず扱える様子です。
>
> Live demo of copying entities across browser MDI windows. CRUD and sync logic are separated
> from the UI, backed by in-memory SQLite and PostgreSQL. Shows the UI handling
> both browser-local (non-synced) and synchronous (server-synced) screen data
> without caring about the difference.

# Nx‑Rebuild‑New  
Implementation example of the **Divergence Oscillation Model**  
based on the Nexus UI–DB Transformation Architecture

---

## License

**This project is provided under the Nexus Transformation License 1.0  
(Non-Commercial & Commercial Dual License).  
Commercial use requires a separate commercial license agreement or enrollment in the designated GitHub Sponsors program.  
Please refer to the `LICENSE` file for details.**

This repository uses open data published by the Ministry of Education, Culture, Sports, Science and Technology (MEXT) in Japan:  
“Standard Tables of Food Composition in Japan.”  
No commercial datasets are included.

---

## NxTypeMapper Added

This repository now supports **NxTypeMapper**.  
NxTypeMapper is a general-purpose type conversion engine that absorbs  
type mismatches (non-isomorphic types) occurring between  
client, server, and database environments.

Detailed documentation is available in `/Document/NxTypeMapper README`.

---

# What is Nx‑Rebuild‑New?

This repository is an implementation example that incorporates the new  
web system development foundation **Nexus Architecture**.

Nexus Architecture does not replace existing enterprise web architectures  
(such as Controller / Service / Repository / DTO / Validation structures).  
Instead, it is an **abstract architecture that can be added as a module  
on top of existing structures**.

---

## Key Feature of Nexus Architecture

### **The client and server can share *exactly the same object structure*.**

This enables:

- Declarative CRUD
- Automatic propagation of schema changes
- Structural stability even in large-scale systems

---

## Purpose

- To establish a development foundation where  
  **individual developers, AI-assisted workflows, and large teams  
  can write CRUD using the same structure**
- To simplify distributed system development and prevent  
  **data inconsistencies and system failures** caused by CRUD  
  across multiple clients

Nx‑Rebuild‑New is developed as an implementation example of Nexus Architecture,  
where **BaseDataObj** is the smallest CRUD unit.

---

# What Nexus Architecture Provides

### ✔ BaseDataObj-centered CRUD  
UI, API, and DB share the same structure, reducing unnecessary DTO conversions and intermediate relays (while allowing business rules and validation to be placed simply where needed).

### ✔ Complete isomorphism between client and server  
Because both sides handle the same `BaseDataObj`, the CRUD structure stays stable and schema changes propagate automatically.

### ✔ Strong resistance to schema changes  
Because shared structures are reflected directly on both sides, the design is highly resilient to specification changes.

### ✔ Simplified CRUD implementation  
UI and API code become nearly identical, and new entities are completed simply by creating **derived classes**.

### ✔ Modularization at the entity level  
Provides loose coupling so that even massive systems do not break down structurally.

---

# Target Users

- Individual developers
- AI-driven development workflows
- Large-scale development teams
- Enterprise systems (many entities)

※ “Entity” refers not only to single records, but also to  
**the smallest unit of user input spanning multiple tables**.

---

# Overview of Nexus Architecture (Simplified)

Nexus Architecture is based on the principle:

**“BaseDataObj operates as the smallest CRUD unit.”**

### Core Principles

- Direct DB operations occur **only through BaseDataObj CRUD**
- Operations spanning multiple entities are  
  **loops over collections of BaseDataObj**
- UI and “user input entities” have a 1:1 relationship  
  (※ user input entity = smallest input unit spanning multiple tables)

### Effects

- Functionality can be implemented per entity
- Aggregations and complex processing can be separated into other modules
- Resilient to specification changes
- Because the client and server share the same model,  
  the CRUD structure remains stable

---

# Benefits of UIs with Local DB (WASM / Desktop Applications)

Nexus Architecture’s **Divergence Oscillation Model** assumes  
a local DB (SQLite / WASM FS / various native storage).  
Therefore, in WASM UIs or desktop applications  
(Electron / WPF / WinUI / Qt / Flutter Desktop, etc.),  
the following properties hold in any UI environment with a local DB:

- Nexus Architecture can be used as a development foundation regardless of runtime environment
- Full CRUD operation with or without synchronization
- Entity abstraction via `BaseDataObj` / `BaseDataObjMgr`
- UI abstraction handling collections of multiple entities is possible
- Safe autonomous CRUD management of entities on the client side
- Easy implementation of copy/paste features
- UI base classes can handle both synchronized and unsynchronized modes  
  (input screens per entity type can also be abstracted)
- New entity CRUD can be bolted on with zero intrusion into existing systems
- For browser UIs, gradual migration is possible by treating existing UI as “paging-only”
- Desktop environments allow faster local CRUD than WASM
- Large-scale entities can be safely handled locally

---

# Divergence Oscillation Model

The Divergence Oscillation Model is an architecture designed to  
**“share identical schemas and identical class structures between client and server, completely unifying synchronization and local operations,”**  
and serves as an abstract model for safely handling differences when client and server states  
**diverge**.

In practice:

- Multiple computers share isomorphic schemas
- Entities act as autonomous objects on each side
- They hold and synchronize snapshots (partial / full) of data
- While maintaining consistency
- An abstract structure to avoid system failure

Each computer forms multiple projections—such as UI, work, storage, and canonical projections—and by managing differences, oscillations, and convergence while keeping processing symmetric between client and server, it achieves **consistent behavior as a single computer** even in distributed environments.

This structure is supported by:

- `BaseDataObj`
- `BaseDataObjMgr`
- `Sync` wrappers
- Homomorphic interface structures

In addition, keeping processing symmetric between server and client allowed us to keep the overall structure simple as a result.

---

# Conclusion of Nexus Architecture: Single-Computer Model

Nexus Architecture provides an abstraction foundation  
that allows UI implementers and application logic implementers  
to treat distributed environments as a **single computer**.

Distributed failures (sync drift, ordering collapse, retries, partial failures, etc.)  
are absorbed by `BaseDataObj` / `SyncBaseDataObj`,  
so UI implementers do not need to handle distributed complexity.

Physical-layer behaviors such as network outages, DB failures, and server downtime  
are isolated outside CRUD processing and treated as a domain separated from application logic.

As a result:

- UI implementers can develop as if handling a “single computer”
- Network engineers only need to handle the limited scope of `SyncBaseDataObj`

This structural separation is established.