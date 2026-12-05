# Divergence-Oscillation Model (Polymorphic Projection)

### 1. Core Concept
**"A Self-Contained Architecture Loosely Coupled from Both UI and Network"**

This model is an architectural paradigm designed to completely decouple core application logic from UI (presentation layer) and network (communication and synchronization timing) concerns, transparently **projecting** a single unified domain and data foundation (`NxRebuild.shared`) onto any execution environment.

Transcending traditional communication-bound frameworks such as "Client-Server" or "Offline-First," it **behaves like a standalone system across all environments while abstracting synchronization itself as a polymorphic behavior**.

---

### 2. Three Structural Principles
*   **Divergence**
    Starting from a single UI- and runtime-agnostic blueprint (`[NxObjsMetaData]` / `BaseDataObj` / `NxTypeMapper`), the core is isomorphically instantiated and diverged into both the Server side (PostgreSQL: Source-of-Truth) and the Client side (SQLite / In-Memory: Client Timeline of Truth).
*   **Oscillation**
    Reconciles and oscillates between the diverged server and client timelines via JSON snapshots, diffs, or chunk-based synchronization (`SyncBaseDataObj`).
*   **Polymorphic Projection**
    Completely closed off from external dependencies (UI frameworks or network availability), the core model is projected into diverse forms—such as a Server API, Blazor WASM, Desktop App, or Headless Batch—depending on the execution context, without altering its internal structure.

---

### 3. Essential Characteristics
1.  **Abstraction of Synchronization Timing, Not "Offline-First"**
    *   Offline capability is merely a byproduct of this model.
    *   Behind the abstraction interface (`IBaseDataObj`) exposed to the UI, **synchronization policies (real-time, on-demand, batch, or strictly local) can be freely swapped later** simply by choosing whether and how to wrap the core with `SyncBaseDataObj`.
    *   Note that while the standard abstract classes are implemented as on-demand by default, they can be overridden directly at the abstract level or partially re-implemented as concrete classes to behave as Offline-First depending on the use case.

2.  **Complete Transparency from the UI Layer (Standalone Developer Experience)**
    *   From the perspective of the UI layer, it appears as though it is interacting directly with a local standalone system.
    *   UI developers are completely freed from infrastructure noise such as network latency, asynchronous API orchestration, and conflict resolution.

3.  **Self-Containment Closed Off from External Dependencies**
    *   Because it is encapsulated as a pure domain space unaffected by the evolution of UI frameworks or changes in communication protocols, it achieves high portability and long-term maintainability.

---

### 4. Conclusion (Target Domains & Advantages)
In this model:
*   As the core engine on the client side, it **significantly simplifies implementation for mission-critical systems where network disruption would be fatal**.
*   On the UI side, it demonstrates particular superiority in **implementing complex data-entity editing UIs spanning multiple tables and multiple records**.

