# Nexus Data Sync Model (CRUD Pipeline Structure) Overview

Nexus data management is designed around three structures:  
**"Base" (Canonical & Entity Database CRUD Line)**, **"Sync" (Sync CRUD Line)**, and **"Controller" (Line Connection Point)**.

This structure maintains data consistency between client and server while safely enabling bidirectional synchronization.

---

## 1. BaseDataObj (Canonical and Entity Database CRUD Line)

`BaseDataObj` represents **the actual entity data on the server and the actual client-side database entity**, serving as the canonical source for CRUD operations.

- Holds server database records
- Also holds client-side database records
- JSON conversion (`TblToJson` / `JsonToTbl`)
- Canonical CRUD operations such as locking, updating, and saving
- Implements `IBaseDataObj`

`BaseDataObj` is **the center of the "Canonical CRUD Line" on both the server and the client**.

---

## 2. SyncBaseDataObj (Sync CRUD Line)

`SyncBaseDataObj` is a **wrapper** encapsulating `BaseDataObj`, responsible for client-side CRUD operations and server synchronization.

- Holds `BaseDataObj`
- Sends CRUD operations to the server via API calls
- Applies JSON returned from the server to the local side
- Implements `ISyncBaseDataObj`

`SyncBaseDataObj` is **the client-side Sync CRUD Line**.

---

## 3. BaseDataObjMgr (Manager of the Canonical CRUD Line)

`BaseDataObjMgr` manages a collection of `BaseDataObj` instances and oversees server-side CRUD operations.

- Loads data from the database
- Creates, finds, and disposes `BaseDataObj` instances
- Executes `BaseDataObj` methods through this class even for deleting entity data
- Implements `IBaseDataObjMgr` / `IsrvBaseDataObjMgr`

`BaseDataObjMgr` is **the manager of the Canonical CRUD Line**.

---

## 4. SyncBaseDataObjMgr (Manager of the Sync CRUD Line)

`SyncBaseDataObjMgr` encapsulates `BaseDataObjMgr` and manages a collection of `SyncBaseDataObj` instances.

- Holds `BaseMgr`
- Creates and manages `SyncObj` instances
- Handles synchronization with the API
- Implements `ISyncBaseDataObjMgr`

`SyncBaseDataObjMgr` is **the manager of the Sync CRUD Line**.

---

## 5. NxDataController (Server-Side CRUD Line Connection Point)

`NxDataController` receives CRUD requests from the `Sync` side and accesses the server database through `BaseDataObjMgr`.

- Receives requests from `SyncObj` / `SyncMgr`
- Operates on the database using `BaseDataObj` and its `Mgr`
- Returns JSON to be applied to the sync line

`Controller` is **the gate connecting the Canonical Line and the Sync Line**.

---

## CRUD Processing Line Flow (Sync Cycle)

1. **UI → SyncObj**  
   A CRUD operation occurs on the client side

2. **SyncObj → Controller**  
   Sends the CRUD request via an API call

3. **Controller → BaseMgr / BaseObj**  
   Processed on the server-side Canonical CRUD Line

4. **Controller → SyncObj (JSON Return)**  
   Returns the processing result to the sync line

5. **SyncObj → Local DB**  
   Applies the JSON locally and updates the sync line

Through this cycle, **a structure is established in which the server-side Canonical CRUD Line and the client-side Sync CRUD Line always remain consistent**.

---

## Characteristics of This Structure

- Complete separation between `Base` (canonical) and `Sync` (synchronization)
- The CRUD processing line cycle does not break down
- Safe for the UI because it works with the sync line
- Robust because the server side deals only with the canonical line
- Type consistency is guaranteed by interfaces
- Easy to extend and directly applicable to other data types