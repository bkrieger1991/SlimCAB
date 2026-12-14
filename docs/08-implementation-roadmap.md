# Implementation Plan & Phase Roadmap

> **Objective:** Deliver SlimCAB in 6 incremental phases, establishing a working replacement for shared spreadsheets early and progressively adding CAB moderation, incident lookup, and QM reporting capabilities.

---

## Phase Overview

```mermaid
flowchart LR
    P1["Phase 1: Foundation & Auth"] --> P2["Phase 2: System Catalog & Freezes"]
    P2 --> P3["Phase 3: Dev Quick-Add & Drafts"]
    P3 --> P4["Phase 4: CAB Spotlight Meeting"]
    P4 --> P5["Phase 5: Fail-Case Incident Lookup"]
    P5 --> P6["Phase 6: QM Reports, Feeds & Series"]
```

---

## Phase 1: Foundation, Solution Setup, Auth & Database Base
**Goal:** Runnable container setup with dark MudBlazor shell, authentication, and switchable database backend (SQLite / PostgreSQL).

* **Deliverables:**
  * Create solution layout (`SlimCAB.Domain`, `SlimCAB.Application`, `SlimCAB.Infrastructure`, `SlimCAB.Web`, `SlimCAB.Tests`).
  * Configure `AppDbContext` + `IAppDbContextFactory` with `Sqlite` (WAL mode) and `PostgreSQL` providers and initial migrations.
  * Configure generic OIDC + Local Auth (`Auth:Mode = Local | Oidc | Hybrid`), JIT `AppUser` provisioning, and roles (`Viewer`, `TeamMember`, `Moderator`, `Admin`).
  * Set up `SlimCabTheme`, `MainLayout`, sidebar navigation, `/health` endpoint, `Dockerfile`, and Compose files.
* **Acceptance Criteria:**
  * App starts via `docker compose up` with SQLite out of the box or PostgreSQL via configuration.
  * Login works locally and against any standard OIDC provider.

---

## Phase 2: Master Data, System Catalog & Freeze Windows
**Goal:** Allow admins to maintain teams, sites, systems, dependencies, URL match rules, and freeze windows.

* **Deliverables:**
  * CRUD for `Team`, `Site`, `ManagedSystem` (`OwnerTeam`, `Criticality`, `Sites`).
  * Management of `SystemDependency` (directed edges + cycle protection in `DependencyGraphResolver` with unit tests).
  * Management of `UrlMatchRule` + local matching (`UrlPatternMatcher` with unit tests).
  * Management of `FreezeWindow` (`SoftWarning` vs. `HardFreeze`, global / site / system scope).
* **Acceptance Criteria:**
  * Admins can maintain systems, dependencies, URL rules, and freeze windows through the Catalog UI.
  * URL pattern and dependency graph tests pass.

---

## Phase 3: Development Teams (Quick Entry, Drafts & Conflict Detection)
**Goal:** Fast, low-friction change entry that replaces manual spreadsheets immediately.

* **Deliverables:**
  * `ChangeRequest` entity (with 1..N `AffectedSystems`), `ChangeStateMachine`, and append-only `AuditWriter`.
  * `QuickAddChangeDialog` (shortcut `N`), team defaults, pinned team systems, time window chips.
  * Progressive disclosure for risk, test, downtime, and rollback fields.
  * Generic `Reference Links` with local system suggestions via `UrlPatternMatcher`.
  * Live conflict & freeze window warnings (`ConflictDetector`).
  * `Team Drafts` (unscheduled drafts) + one-click `Schedule for CAB` + one-click `Duplicate`.
  * `PendingFeedbackBanner` for overdue team changes (`Completed`, `Rolled Back`, `Reschedule`).
* **Acceptance Criteria:**
  * Routine changes can be logged with a pasted link in under 30 seconds.
  * Every status change and freeze exception appends an immutable `AuditEvent`.

---

## Phase 4: CAB Meeting Moderator (Spotlight Mode & Live Minutes)
**Goal:** Run weekly CAB meetings smoothly on screen shares with real-time participant sync.

* **Deliverables:**
  * `CabMeeting` & `CabMeetingItem` persistence + `CabAgendaBuilder` (Pending Outcomes -> Emergency & Incident Reviews -> Scheduled Changes / Team Batching -> `For Information Only`).
  * `Spotlight Mode` UI with scaled typography, `Up Next` preview, keyboard shortcuts (`J`/`K`/`A`/`C`/`D`/`F`/`Space`), and timebox progress bar.
  * Live `Context & Conflicts` panel (concurrent changes, related systems, active freezes).
  * One-click parking lot (`NeedsClarification`), quick approval conditions, and `Approve All Remaining` for standard changes.
  * `Teams` checklist including `Confirm 0` (`Confirmed: No Changes`).
  * `InMemoryMeetingSyncService` for live follow mode and live `Discussion Requested` flags.
  * `Close Meeting` generating Markdown and plain-text minutes snapshots.
* **Acceptance Criteria:**
  * An entire meeting can be moderated purely via keyboard shortcuts and closed into saved minutes.
  * Secondary browser clients sync focus changes and `Discussion Requested` flags immediately.

---

## Phase 5: Production Incident Lookup (Fail-Case)
**Goal:** Rapid reverse lookup during production incidents.

* **Deliverables:**
  * Top-level `Incident Lookup` page (shortcut `/`) with window presets (`24h`, `72h` default, `7d`, `Custom`).
  * Separate `Direct Changes` and `Related System Changes` (1–2 hops via `DependencyGraphResolver`).
  * Filters by `Site`, `Emergency Only`, and instant text search across title, summary, rollback plan, and links.
  * One-click `Flag as Incident Cause` writing an `AuditEvent`, updating CFR metrics, and queuing the item for the next CAB review.
* **Acceptance Criteria:**
  * 72-hour lookup including 2-hop dependencies cleanly separates direct vs. upstream/downstream changes.
  * Flagged changes appear automatically in `Emergency & Incident Reviews` on the next agenda.

---

## Phase 6: QM Reporting, Exports & Recurring Series
**Goal:** Upward management reporting, audit exports, passive calendar feeds, and recurring change templates.

* **Deliverables:**
  * `Reports & Audit` dashboard filterable by period, site, system, and team (Total Changes, CFR, Emergency Ratio, Freeze Exceptions, Feedback Rate, Average Lead Time, Closed CAB Meetings).
  * `Export CSV` (UTF-8 BOM), `Export PDF Report` (`PDFsharp`, MIT License), and single-change `Export Audit Log`.
  * Passive `.ics` calendar feeds and read-only JSON feed (`/feeds/calendar.ics`, `/feeds/changes.json`).
  * `ChangeTemplate` for recurring release series with draft generation and `Skip Next`.
* **Acceptance Criteria:**
  * PDF and CSV exports render consistent metrics locally inside the container without external dependencies.
  * `.ics` feeds work with standard calendar clients.

---

## Technical Risks & Mitigations

| Risk | Impact | Mitigation |
| :--- | :--- | :--- |
| **Long-lived Blazor circuits holding `DbContext`** | `InvalidOperationException` on concurrent ops, stale state | Never inject scoped `DbContext`; use `IAppDbContextFactory` per operation. |
| **SQLite vs. PostgreSQL migration drift** | Migration failure on one provider | Dedicated migration folders per provider (`Sqlite`, `PostgreSql`) verified cleanly in CI. |
| **SQLite write contention during live CAB meetings** | Brief lock waits on concurrent flags/decisions | Enable `WAL` mode and `busy_timeout=5000` at startup; keep write transactions short. |
| **Varying OIDC claim schemas** | Roles not mapped on sign-in | Configurable `RoleClaimType`, `NameClaimType`, `GroupToRoleMapping`, and `DefaultRole` without vendor-specific code. |
