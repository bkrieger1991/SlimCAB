# PROJECT.md – IT Change Coordination & CAB Meeting App

> **License Target:** Free & Open Source (MIT)  
> **Deployment Model:** Self-Hosted (Docker / Single-Container Focus)  
> **Project Name:** `SlimCAB`

---

## 1. Project Vision & Context

### 1.1 Background & Problem Statement
In mid-sized to larger internal IT departments (reference scenario: ~100 staff across internal software engineering and IT operations in manufacturing), multiple specialized teams work concurrently on critical systems (such as ERP, MES, WMS/logistics, shop-floor data acquisition, EDI interfaces, infrastructure, and BI).

To prevent unintended side effects, unplanned line stops, and scheduling collisions (such as shift operations, maintenance windows, or month-end closings), teams hold a regular coordination meeting — a lightweight **Change Advisory Board (CAB)**:
* At least one representative from each team attends.
* Each team briefly presents planned software or infrastructure changes for the upcoming period.
* Other teams raise concerns, highlight dependencies, or clarify prerequisites.

**The current bottleneck:**  
Many organizations track these meetings in shared spreadsheets — which breaks down once departments grow (locked files, broken filters, unreadable screen shares, missing audit history, and no automated overlap or dependency checks).

**Gap in the open-source ecosystem:**
* **Full ITSM suites** bundle helpdesks and heavy CMDBs that create too much overhead when engineering teams already manage tickets, pull requests, and documentation in dedicated tools.
* **Generic spreadsheet builders** move the spreadsheet to a browser without system dependencies, freeze windows, or a dedicated meeting moderation view.
* **Public changelog tools** target external release notes rather than internal operational coordination.

**Project goal:**  
A self-hosted web application built to answer one operational question cleanly: *Who is changing what on which systems, when, and why — and how do teams review it efficiently in a CAB meeting and trace it during an incident?*

---

## 2. Architectural Principles & Non-Goals

These constraints apply across planning and implementation so the application stays maintainable and easy to self-host:

1. **Zero-Integration & Pull Over Push:**
   * **No outbound API integrations required:** No API tokens for external Git hosts or issue trackers, no chat bots, and no SMTP server dependency.
   * **Rationale:** Internal tools often stall for weeks in security reviews over external API permissions, token rotation, and firewall rules. A self-contained container with zero outbound calls can be deployed quickly.
2. **No Forced CI/CD Change-ID Coupling:**
   * No requirement to embed change IDs into commit messages or branch names. A single business change often spans multiple repositories, config changes, and manual steps.
3. **Not a Second Ticket System:**
   * Technical discussions and code reviews stay in existing primary tools and are linked into SlimCAB via plain **Reference Links**.
4. **Faster Than a Spreadsheet:**
   * Team adoption depends on entry speed. A routine change must take **under 30 seconds** to record.
5. **Simple Self-Hosting:**
   * Straightforward deployment via `docker compose up` with low resource usage and minimal moving parts.

---

## 3. Functional Requirements by Perspective

### 3.1 Perspective A: IT & Engineering Teams
*Goal: Minimize change-entry friction purely through browser UX without external API tokens.*

1. **Local URL Pattern Matching (No API / No Auth):**
   * Admins can register URL prefix or regex rules in the system catalog (e.g., `*/mes/label-printing/*` -> system `MES-LABEL`).
   * Pasting a ticket, pull request, or documentation URL triggers local matching that suggests affected systems and clean link labels without external HTTP requests.
2. **Keyboard-First Quick Entry:**
   * Global shortcut (`N`) and header button opening a fast modal form, pre-populated with the user's team, pinned team systems at the top of the system picker, and one-click time window chips.
3. **Progressive Disclosure Forms:**
   * Routine low-risk changes show only core fields (links, affected systems, title, summary, planned window).
   * Extended fields (downtime duration, test status, rollback capability/plan, stakeholders, freeze exception reason) expand automatically when risk, impact, category, system criticality, or hard freezes require them.
4. **Team Drafts During the Sprint:**
   * Developers can save unscheduled links and notes in `Draft` status in seconds and later schedule ready items into a CAB time window in one click (`Schedule for CAB`).
5. **One-Click Cloning & Recurring Series:**
   * Clone any existing change into a fresh draft (`Duplicate`), or configure `Weekly` / `BiWeekly` / `Monthly` recurring templates with automated draft generation and one-click `Skip Next`.
6. **Live Overlap & Freeze Warnings:**
   * Inline warnings appear during entry if another change targets the same or a dependent system in the same time window, or overlaps an active freeze window.
7. **Pull-Based Overdue Feedback Banner:**
   * A compact top banner lists overdue team changes with direct `Completed`, `Rolled Back`, and `Reschedule` buttons.
8. **Passive Feeds (`.ics` & JSON):**
   * Subscribable iCalendar (`.ics`) and read-only JSON feeds filterable by team, system, site, or downtime status.

---

### 3.2 Perspective B: CAB Meeting Moderator
*Goal: Run meetings with 15–20 team representatives in a calm, legible, structured format.*

1. **Screen-Share Spotlight Mode:**
   * Displays one change at a time with large readable typography, `Up Next` preview, and full keyboard control (`J`/`K`, `A`, `C`, `D`, `F`, `Space`).
2. **4-Section Smart Agenda:**
   * Orders `Pending Outcomes` first, then `Emergency & Incident Reviews`, then `Scheduled Changes` (optionally grouped by team), and finally `For Information Only` (`Standard` changes with one-click `Approve All Remaining` unless flagged with `Discussion Requested`).
3. **Live Context & Conflicts Panel:**
   * Automatically shows concurrent changes, related upstream/downstream systems, and active freeze windows for the focused item.
4. **One-Click Clarification Parking Lot:**
   * Park contentious items as `Needs Clarification` across involved teams and immediately move to the next agenda item.
5. **Per-Item Timebox Indicator:**
   * Subtle progress bar highlighting when an item approaches or exceeds its target slot.
6. **Quick Approval Conditions:**
   * One-click condition chips (`Notify Shift Lead`, `Coordinate with Dependent Team`, `Confirm Maintenance Window`, `Verify Backup Before Start`) plus moderator notes.
7. **Live Team Checklist:**
   * Side panel showing `Reviewed`, `Pending`, and `Confirm 0` (`Confirmed: No Changes`) per active team.
8. **Real-Time Follow Mode & Saved Minutes:**
   * Connected browsers follow moderator navigation live and close into an immutable Markdown and plain-text minutes snapshot.

---

### 3.3 Perspective C: Quality Management & IT Governance
*Goal: Improve production stability, speed up incident triage, and provide audit evidence without extra bureaucracy.*

1. **Immutable Audit Trail:**
   * Append-only `AuditEvent` history per change, plus security, admin, and export events.
2. **Mandatory Classification:**
   * `Standard`, `Normal`, and `Emergency` categories with automatic CAB review enforcement for emergency changes.
3. **Structured Risk, Test & Rollback Capture:**
   * Impact level, downtime minutes, test status, rollback capability/plan, and affected sites.
4. **Lightweight System Catalog:**
   * Systems with owner team, criticality, sites, URL match rules, and directed dependencies (`DependsOn`, `IntegratesWith`, `HostedOn`).
5. **Freeze Window Management:**
   * Global, site-specific, or system-specific `SoftWarning` and `HardFreeze` windows with mandatory exception justifications.
6. **Fast Incident Lookup (72h / 1–2 Hops):**
   * Dedicated `/incident-lookup` page (shortcut `/`) separating direct system changes from 1–2 hop dependency changes, plus one-click `Flag as Incident Cause`.
7. **Executive KPIs & Exports:**
   * Period/site/system/team-filtered metrics (`Total Changes`, `Change Failure Rate`, `Emergency Ratio`, `Freeze Exceptions`, `Feedback Completion`, `Average Lead Time`, `Closed CAB Meetings`) with UTF-8 BOM CSV and MIT-licensed PDF exports.

---

## 4. Core Domain Entities

* **Team:** Name, short code, color, active flag.
* **ManagedSystem:** Name, code, description, criticality, owner team, sites, URL match rules, directed dependencies.
* **Site:** Production plant, headquarters, or global scope.
* **ChangeRequest:** Title, summary, submitting team, 1..N affected systems, category, status, UTC planned/actual windows, impact/downtime, risk/test/rollback metadata, reference links, incident attribution, immutable audit events.
* **ChangeTemplate:** Recurring change series templates per team and systems.
* **CabMeeting / CabMeetingItem:** Session state, decisions, conditions, clarification notes, team confirmations, saved minutes.
* **FreezeWindow:** Time range, title, reason, severity (`SoftWarning` / `HardFreeze`), global/site/system scope.
* **AppUser:** Identity link (`ExternalSubject` / local username), display name, `UserRole`, optional `TeamId`, `SecurityStamp`.
