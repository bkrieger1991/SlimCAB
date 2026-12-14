# Perspective 3: CAB Meeting Moderator

> **Primary objective:** Run a weekly coordination meeting with 15–20 team representatives in a calm, structured, screen-share-friendly view without tiny spreadsheet tables or off-topic deep dives.

---

## 1. Role Understanding & Meeting Reality

CAB meetings bring together software engineering, infrastructure, operations, and quality management. Common pain points in spreadsheet-based meetings include:
* **Unreadable screen shares:** Dense tables, truncated descriptions, and horizontal scrolling.
* **Missing prioritization:** High-risk changes with downtime get rushed at the end while routine updates take up the first 15 minutes.
* **Bilateral side-tracks:** Two teams debate an interface detail while everyone else waits.
* **Unclear completeness:** *"Did we check with the warehouse team, or did they have no changes this week?"*

---

## 2. Functional Requirements & UX Concepts

### 2.1 Screen-Share Spotlight Mode
Instead of a multi-column grid, moderation focuses on **one change at a time** in a high-contrast layout (`CAB Meeting -> Spotlight`):

* **Central Focus Card (`Current Item`):**
  * Prominent `System`, `Team`, `Title`, `Planned Window` (with sites and downtime), and full `Summary (What & Why)` in large readable typography.
  * Supporting details (`Category`, `Risk`, `Impact`, `Test Status`, `Rollback Capability`, `Rollback Plan`, `Reference Links`) shown clearly without cluttering the primary reading block.
* **Next Item Preview (`Up Next`):**
  * Shows the upcoming agenda item and its submitting team so the next presenter is ready.

### 2.2 Keyboard-First Moderation
Moderators can step through the meeting and record decisions via keyboard shortcuts shown in a compact footer bar:

| Key | Action |
| :--- | :--- |
| `ArrowRight` or `J` | Next agenda item |
| `ArrowLeft` or `K` | Previous agenda item |
| `A` | Approve current item & advance |
| `C` | Open bilateral clarification parking lot (`NeedsClarification`) |
| `D` | Defer item (`Deferred`) |
| `F` | Toggle `Discussion Requested` flag |
| `Space` | Pause / resume timebox timer |

### 2.3 Ordered 4-Section Agenda (`CabAgendaBuilder`)
When clicking `Start CAB Meeting`, SlimCAB automatically builds a structured 4-section agenda:

1. **Section 1 – `Pending Outcomes`:**
   * Past changes still missing an outcome (`Completed` / `RolledBack`), cleared in the first two minutes.
2. **Section 2 – `Emergency & Incident Reviews`:**
   * `Emergency` changes and items flagged via `Flagged as Incident Cause`.
3. **Section 3 – `Scheduled Changes`:**
   * `Normal` changes sorted by criticality (`HardFreeze` conflicts, `MaintenanceWindow`, `High` risk first), with an optional `Group normal changes by team` toggle so a team representative can present all their items together.
4. **Section 4 – `For Information Only`:**
   * `Standard` routine changes grouped at the end. Any participant can set `Discussion Requested` (`Icons.Material.Outlined.PanTool`); unflagged standard items can be bulk-approved in one click (`Approve All Remaining`).

### 2.4 Live Context & Conflict Panel
Alongside the focused card, the context panel automatically shows:
* **Simultaneous Changes:** Other changes overlapping within the time window buffer.
* **Related Systems:** Changes on upstream/downstream dependencies defined in `SystemDependency`.
* **Active Freeze Windows:** Overlapping `SoftWarning` or `HardFreeze` windows.

### 2.5 One-Click Parking Lot (`Needs Clarification`)
If a bilateral discussion stalls the meeting:
* Moderator presses `C` (or clicks `Park for Clarification`).
* Selects involved teams and adds a short `Clarification Note`.
* The change transitions to `NeedsClarification`, appears in the `Action Required` tab on the Changes page, and the agenda immediately moves to the next item.

### 2.6 Per-Item Timebox Bar
* Subtle progress bar per focused item with configurable target duration (default `90 seconds`).
* Transitions smoothly from neutral (`Primary`) to `Warning` at 80% and `Error` at 100% without blinking or audio alerts.

### 2.7 Quick Approval Conditions
With a single click before approving, the moderator can toggle standard conditions:
* `Notify Shift Lead`
* `Coordinate with Dependent Team`
* `Confirm Maintenance Window`
* `Verify Backup Before Start`
* Combined with an optional `Moderator Note`, persisted in both the `AuditEvent` and meeting minutes.

### 2.8 Live Team Checklist
A `Teams` tab in the side panel tracks every active team:
* `Reviewed` when all team items have a decision,
* `Pending (N)` while items remain open,
* `Confirm 0` (`Confirmed: No Changes`) for teams with zero submitted changes so no team is accidentally skipped.

### 2.9 Real-Time Participant Sync (`Live Follow Mode`)
Using Blazor `InteractiveServer` and `IMeetingSyncService`, moderator navigation, decisions, and `Discussion Requested` flags broadcast in real time to all connected clients, allowing participants to follow along and inspect reference links in their own browser.

### 2.10 Close Meeting & Minutes Snapshot
Clicking `Close Meeting` freezes the session and stores an immutable snapshot (`SummaryMarkdownSnapshot` and `SummaryPlainTextSnapshot`) organized by approved changes, scheduled downtimes, parked clarifications, deferred/rejected items, emergency reviews, and team confirmations, with one-click copy buttons for Markdown and plain text.
