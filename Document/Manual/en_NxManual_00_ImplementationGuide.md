# Nexus Architecture: Team Topology & Implementation Patterns

> This document explains what forms a self-contained unit in this architecture. The team structures shown below are illustrative examples.

## 1. Self-Contained Entity-CRUD Module Structure and Team Topology

In the Nexus Architecture, a "module" is not a horizontal split across technical layers such as communication, business logic, and database layers. Rather, it refers to an entity-scoped structural unit that bundles the following three elements into a single set:

| Component | Primary Classes | Role |
| --- | --- | --- |
| API | `NxDataController` | Provides entity-specific endpoints for saving, retrieving, locking, deleting, and related operations |
| CRUD Class | `BaseDataObj`, `BaseDataObjMgr`, `[NxObjsMetaData]` | Manages the entity's data structure, SQL, validation, and data collections (via the manager) |
| Sync Wrapper | `SyncBaseDataObj`, `SyncBaseDataObjMgr` | Invokes APIs from the client side and synchronizes local data with server data |

Table structures are designed in accordance with the schema conventions defined via `[NxObjsMetaData]` (refer to the Local CRUD Manual for details).

While traditional web development typically divides work horizontally by technical layer, this architecture is designed so that implementation can be completed per entity-CRUD unit—much like building a small, independent application. A small team, or even a single engineer, can implement an entire entity end-to-end.

**Note: Aligning Organizational Structure with System Design (Inverse Conway Maneuver) & Expanding Engineer Scope**
While dividing roles by technical layers (DB, API, Frontend)—a common practice in large-scale development—leverages deep specialization, cross-layer coordination overhead can become a bottleneck in smaller teams or fast-changing environments. By encapsulating the system structure as entity-based vertical slices, this architecture naturally facilitates the **Inverse Conway Maneuver—guiding the formation of small, autonomous teams from the ideal architectural structure**.

Furthermore, because complex infrastructure concerns such as communication control, pessimistic locking, and type conversion are hidden within the core layer, individual engineers can **seamlessly expand their scope across layers (DB, API, and UI) by leveraging their existing skill sets, with minimal learning curve or tech-stack updates**.


### Role Structure and Ownership Within a Module

| Layer / Module Unit | Components & Tech Stack | Ownership Style |
| --- | --- | --- |
| Entity CRUD Module (Vertical slice per entity) | API, CRUD classes (including managers), Sync wrappers (including managers) | Because all three components are grouped per entity, a single entity can easily be completed by a small team (or a single developer) |
| UI / UX Application Layer (Client views onto which entities are projected) | `ClientApplications` (Blazor WASM / WPF / MAUI, etc.), connected via `IBaseDataObj` | Developers can focus solely on building screens and operability (such as MDI) by binding the `IBaseDataObj` provided by the entity module to the UI |

### Inter-Entity Collaboration and Schema Changes

Passing data from one entity into the detail rows of another entity still occurs in this architecture, and schema changes will naturally affect dependent parts just as in conventional systems. However, this structure is intended to contain that impact within the relevant entity module and integration points, preventing changes from rippling across multiple layers throughout the entire system.

### Design Intent of This Structure

- **Reduced coordination overhead and small-app development agility**: Because "API, CRUD, and Sync" are bundled per entity, individual development units do not bloat even as the overall system grows, enabling small units to develop in parallel.
- **Reusing backend data-processing assets on the client**: Aggregations and complex search queries are defined as SQL within the entity module (`NxRebuild.shared`) and can be used directly in the client environment, eliminating the need to write separate, complex data-manipulation logic on the frontend.
- **Lower cognitive load for frontend implementation**: UI developers bind `IBaseDataObj` to screens as if manipulating local objects in memory, allowing them to focus on usability and workflow design without dealing directly with underlying SQL, synchronization, or API communication.

---

## 2. Aggregation Pattern Using Client-Side Work Tables

Because this model maintains an in-memory database on the client with the same schema as the server (such as SQLite In-Memory), small aggregations and queries can be completed locally on the client, reducing server load and network round-trips.

In this section, a "work table" refers to a temporary table used specifically to hold data for calculation purposes.

Even for complex aggregations involving multiple detail lines and conditions, you can adopt a **two-step SQL pattern using a work table** instead of assembling calculations in application code (such as nested `foreach` loops).

### Implementation Flow (Example: Clicking a "Calculate" Button on Screen)

1. **Staging (Building a calculation-ready state)**
   - When the user clicks the "Calculate" button on the UI, a dedicated method on the concrete class in the core layer (e.g., `InsertCalcTableAsync()`) is called.
   - Unsaved data currently being edited on screen and entity records spanning multiple tables are bulk-inserted into a work table in the client-side in-memory database to prepare a consistent dataset for calculation.
2. **Executing declarative aggregation SQL and returning results**
   - Once the work table is populated, pure aggregation SQL (`GROUP BY`, `SUM`, `CASE`, etc.) is executed, and an array formatted for screen display (DTO / model list) is returned directly to the frontend.

```

// Example UI (frontend) implementation: callable without awareness of underlying SQL or DB structure
private async Task OnCalculateClicked()
{
    // 1. Load in-progress multi-table data into the client-side work table
    await _dataMgr.InsertCalcTableAsync();

    // 2. Execute aggregation SQL from the staged state and bind the returned list to the UI
    _summaryList = await _dataMgr.GetCalculatedSummaryAsync();
}
```


### Design Intent of This Pattern

* **Reducing server load and network latency**: Medium- and small-scale aggregations can run entirely within the client device's CPU and memory, avoiding load on the API server and primary database (such as PostgreSQL) while delivering immediate UI responsiveness.
* **Clear, maintainable logic**: Delegating complex grouping, conditional branching, and rounding rules to declarative SQL rather than imperative code keeps the logic straightforward and easy to maintain.
* **Flexibility to switch execution targets by data scale**: If data volume grows significantly in the future and client-side computation becomes heavy, the same "work table + aggregation SQL" structure is designed to be easily shifted to server-side execution (PostgreSQL). Note that care should be taken where SQL dialect differences exist between the client and server.
