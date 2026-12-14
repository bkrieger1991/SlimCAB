# Perspective 1: Quality Management & IT Governance (QM)

> **Primary objective:** Traceable change documentation without administrative overhead, verifiable records for internal and external audits (such as ISO 9001, ISO 27001, TISAX, NIS2), and aggregated metrics for upward reporting to IT management and executive leadership.

---

## 1. Role Understanding & Expectations

The quality management department typically does not intervene in daily deployments, but is responsible for process compliance, traceability, and risk transparency:

* **Evidence for auditors:** Who requested, reviewed, approved, and executed which change on which production-relevant system, when, and with what outcome?
* **Upward management reporting:** Executive leadership and site managers do not need technical ticket details, but aggregated metrics and trends: *How stable are changes? What share consists of unplanned emergency changes? Are freeze windows respected?*
* **Prevention before rework:** Clear classification, visible dependencies, and mandatory freeze windows help prevent production or month-end closing disruptions beforehand.

---

## 2. Functional Requirements in Detail

### 2.1 Complete, Immutable Audit Trail (`AuditEvent`)
Every state-changing action on a change, approval, freeze window, catalog item, user account, or export is logged append-only. Existing audit entries cannot be edited or deleted in the UI or application layer.

* **Fields recorded per event:**
  * `Id` (UUID)
  * `ChangeRequestId` (optional; system, freeze, user, and export events use `EntityType` + `EntityId`)
  * `OccurredAtUtc` (exact UTC timestamp)
  * `ActorUserId` & `ActorDisplayName` (snapshot of the display name at the time of the action)
  * `ActorTeamName` (snapshot)
  * `EventType` (e.g., `Created`, `Updated`, `StatusChanged`, `Approved`, `ConditionAdded`, `Deferred`, `Completed`, `RolledBack`, `FreezeExceptionApproved`, `FlaggedAsIncidentCause`, `ReportExported`)
  * `Summary` (structured plain-text summary, e.g., `"Status changed from InReview to Approved"`)
  * `DetailsJson` (compact before/after snapshot of relevant fields)
  * `CabMeetingId` (if the action occurred during a CAB meeting)
* **UI representation:** Chronological timeline on the detail page of each change (`Change History`), filterable and exportable as CSV.

### 2.2 Mandatory Change Classification
Each change is assigned to one of three categories (`ChangeCategory`):

| Category (UI Label) | Meaning & Process Rule | CAB Handling |
| :--- | :--- | :--- |
| `Standard` | Low risk, recurring routine procedure without downtime (e.g., routine patch, content or config update). | Grouped under `For Information Only`; bulk approval is possible unless a team flags `Discussion Requested`. |
| `Normal` | Regular functional or technical change requiring cross-team coordination. | Reviewed individually in the CAB meeting before execution; transition to `Approved` required. |
| `Emergency` | Time-critical incident fix (hotfix) executed immediately or outside regular windows. | Can be recorded retroactively or immediately. Automatically placed as a priority review item on the next CAB meeting agenda (`Emergency & Incident Reviews`). |

### 2.3 Structured Risk, Test & Rollback Capture
To meet compliance requirements without overloading routine changes, the following indicators are recorded in structured form:

* **Expected Impact (`ImpactLevel`):** `None` (no downtime), `BriefInterruption` (brief interruption < 5 min), `MaintenanceWindow` (planned maintenance downtime).
* **Estimated Downtime (`DowntimeMinutes`):** Required whenever `ImpactLevel != None`.
* **Risk Level (`RiskLevel`):** `Low`, `Medium`, `High`.
* **Test Status (`TestStatus`):** `NotApplicable`, `TestedOnStaging`, `VerifiedInProductionLike`, `Untested` (when `Untested` + `RiskLevel >= Medium`, a warning badge appears in the CAB meeting).
* **Rollback Capability (`RollbackCapability`):** `AutomatedOrSimple`, `ManualStepsRequired`, `NoDirectRollback` (e.g., destructive database migration).
* **Rollback Plan (`RollbackNotes`):** Required when `RiskLevel == High`, `ImpactLevel == MaintenanceWindow`, or `RollbackCapability == NoDirectRollback`.
* **Affected Sites (`Site`):** Selection of one or more plants/sites or `Global` (e.g., `Plant 1`, `Plant 2`, `Headquarters`, `All Sites`).

### 2.4 Lightweight System Catalog ("Mini-CMDB")
Instead of a full CMDB, only the master data required for governance and risk assessment is maintained:

* **System (`ManagedSystem`):**
  * `Name`, `Code` (e.g., `ERP-CORE`), `Description`
  * `OwnerTeamId` (responsible owner team)
  * `Criticality` (`Low`, `Medium`, `High`, `Critical`) — `Critical` systems trigger extended required fields during change entry
  * `Sites` (associated sites)
  * `UrlMatchRules` (local prefix or regex patterns for automatic system suggestions when pasting links)
  * `IsActive` (archived instead of hard-deleted so historical audit records remain consistent)
* **Directed Dependencies (`SystemDependency`):**
  * Relationship `SourceSystem` -> `TargetSystem` with `DependencyType` (`DependsOn`, `IntegratesWith`, `HostedOn`) and short `Notes` (e.g., `"Real-time label printing queue"`).
  * Supports both proactive conflict warnings and post-incident dependency lookup.

### 2.5 Change Freeze Window Management (`FreezeWindow`)
* **Attributes:** `Title`, `Reason`, `StartUtc`, `EndUtc`, `Severity` (`SoftWarning` or `HardFreeze`), `Scope` (`AppliesToAllSystems`, specific sites, or specific systems).
* **Behavior:**
  * `SoftWarning`: Displays an inline warning during entry and in the CAB meeting; saving remains permitted.
  * `HardFreeze`: Saving and approval require a populated `FreezeExceptionReason`. Events `FreezeExceptionRequested` / `FreezeExceptionApproved` are recorded in the audit trail and listed in management reports.

---

## 3. Management Reporting (Upward Reporting)

Quality management requires compact summaries for department heads, IT governance boards, and executive management on the **`Reports & Audit`** page.

### 3.1 Summary Dashboard (Filters: Period, Site, System, Team)
All metrics can be filtered by date range (`Last 30 Days`, `This Month`, `This Quarter`, `This Year`), `Site`, `System`, and `Team`:

1. **Total Changes:** Overall change count broken down by category (`Standard` / `Normal` / `Emergency`).
2. **Change Failure Rate (CFR):** Percentage of completed changes marked `RolledBack` or `CausedIncident = true`.
3. **Emergency Ratio:** Share of unplanned `Emergency` changes.
4. **Freeze Exceptions:** Count and detailed list of changes within `HardFreeze` windows including exception reasons.
5. **Feedback Completion Rate:** Percentage of completed changes with an explicit outcome recorded (`Completed` / `RolledBack`).
6. **Average Lead Time:** Mean lead time between change creation and planned start time.
7. **Closed CAB Meetings:** Count of completed CAB sessions and team confirmation metrics.

### 3.2 One-Click Exports
* **Structured PDF Management Report (`Export PDF Report`):**
  * Print-ready report generated locally via the MIT-licensed library `PDFsharp` without external services:
  * Header metadata (date range, filters, generation timestamp, exporter), KPI summary table, `Emergency` changes, `RolledBack` / incident-causing changes, and `Freeze Exceptions` with reasons.
* **Raw Audit CSV Export (`Export CSV`):**
  * UTF-8 BOM CSV export containing all change metadata, approval status, conditions, execution outcome, and incident flags for auditors and spreadsheet tools.
* **Single-Change Audit Dossier (`Export Audit Log`):**
  * Exports the complete `AuditEvent` history of an individual change for targeted audit sampling.

---

## 4. Governance Roles & Permissions

For the full permission matrix and OIDC group mapping rules, see [10-roles-and-permissions.md](10-roles-and-permissions.md).

| Role | Typical Users | Scope in SlimCAB |
| :--- | :--- | :--- |
| `Viewer` | Executive leadership, auditors, stakeholders | Read-only access to changes, calendar, system catalog, incident lookup, and `Reports & Audit` (including CSV/PDF exports). |
| `TeamMember` | Developers, operations staff | All `Viewer` permissions + create/edit/duplicate changes and recurring series, toggle `Discussion Requested`, record outcomes (`Completed`, `Rolled Back`, `Reschedule`), flag incident causes. |
| `Moderator` | CAB chairs, change managers, QM | All `TeamMember` permissions + start/close CAB meetings, record decisions/conditions, approve standard batches, confirm team `No Changes`. |
| `Admin` | IT leads, platform administrators | All `Moderator` permissions + manage teams, sites, system catalog, dependencies, URL match rules, freeze windows, local users, and sample data. |

> **Audit Principle:** Even an `Admin` cannot edit or delete `AuditEvent` entries. Changes and catalog records use `Canceled` or `IsActive = false` rather than hard deletion.
