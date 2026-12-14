# Perspective 4: Production Incident Lookup (Fail-Case)

> **Primary objective:** When a production or shop-floor incident occurs, every minute counts. Operations and support staff must immediately identify recent changes on the affected system **and on its upstream or downstream dependencies** without digging through multiple tools.

---

## 1. Role Understanding & Stress Scenario

* **Monday morning, 06:30:** A production line reports failing label printing or delayed ERP order confirmations.
* **Time pressure:** The on-call responder may not know internal team structures or repository names; they only know which system or plant is impacted.
* **Common blind spot:** Searching only for changes on System X shows nothing — because the root cause was an overnight update to an **upstream dependency Y** that System X relies on.

---

## 2. Functional Requirements & UX Concepts

### 2.1 Dedicated Fast Entry: `Incident Lookup`
* **Top-level navigation & shortcut:** Available from the top navigation bar, sidebar (`Incident Lookup`), and the global `/` keyboard shortcut from anywhere in the app.
* **Zero-scroll layout:** Filter controls stay pinned at the top; results update immediately as filters change.

### 2.2 Lookback Window Presets
One-click UTC lookback presets:
* `Last 24 Hours`
* `Last 72 Hours` **(default)**
* `Last 7 Days`
* `Custom Range` (manual UTC start/end)

Matches changes whose `ActualCompletedAtUtc`, `PlannedStartUtc`, or `PlannedEndUtc` falls within the selected window (excluding `Draft` and `Canceled`).

### 2.3 Dependency Blast-Radius Search (`DependencyGraphResolver`)
When a system is selected, results are split cleanly into two groups:

1. **Direct Changes:**
   * Changes where the selected system is listed in `AffectedSystems`.
2. **Related System Changes (Dependency Graph):**
   * Changes on systems connected via `SystemDependency`.
   * **Configurable depth:** Switch between `1 Hop (Direct Dependencies)` (default) and `2 Hops (Extended Dependencies)` with explicit relationship labels (e.g., `Via <System>`).

### 2.4 High-Signal Filters & Full-Text Search
Side-by-side filters for rapid narrowing:
* **Site Filter:** All sites or a specific site (e.g., `Plant 2`).
* **Emergency Only Toggle:** Isolate urgent hotfixes immediately.
* **Instant Text Search:** Matches across `Title`, `Summary`, `RollbackNotes`, and `ReferenceLinks`.

### 2.5 Actionable Incident Result Card
Each result card shows critical operational context at a glance:
* **Relative age & timestamp:** e.g., `6h ago (2026-12-14 01:30 UTC)`.
* **System & relationship badge:** `Direct` or dependency path badge, plus all `AffectedSystems`.
* **Submitting team & contact person:** Team name and creator display name so responders know immediately whom to contact.
* **Full summary:** Un-truncated explanation of what changed.
* **Rollback capability & rollback plan:** Badge (`AutomatedOrSimple`, `ManualStepsRequired`, `NoDirectRollback`) plus `RollbackNotes`.
* **Clickable `Reference Links`:** Direct access to external tickets, PRs, or runbooks.

### 2.6 Incident Attribution & Feedback Loop (`Flag as Incident Cause`)
When a change is identified as an incident trigger or contributing factor:
* **One-click action `Flag as Incident Cause`** directly on the card (available for `TeamMember`, `Moderator`, and `Admin`).
* Optional fields:
  * `Incident Reference Link` (e.g., link to the incident ticket)
  * `Incident Notes` (brief description of impact)
* **Effects:**
  1. Appends an immutable `AuditEvent` (`FlaggedAsIncidentCause`).
  2. Increments the **Change Failure Rate (CFR)** in `Reports & Audit`.
  3. Surfaces the change automatically in `Emergency & Incident Reviews` at the next CAB meeting so missing dependencies or process gaps can be addressed.

---

## 3. Non-Functional Requirements

* **Query speed:** 72-hour lookups including 2-hop graph resolution remain fast via composite database indexes on `PlannedStartUtc`, `ActualCompletedAtUtc`, `Status`, and `ManagedSystemId`.
* **Low-friction read access:** All authenticated users (`Viewer` through `Admin`) can query `Incident Lookup` during an incident.
* **Dark-mode legibility:** Calm dark theme with high-contrast badges for `Emergency`, `RolledBack`, and `NoDirectRollback`.
