# Perspective 2: Software Development Teams & IT Operations

> **Primary objective:** Change entry is often treated as an unwelcome chore in daily engineering work. Every unnecessary click reduces data quality. A routine change should be entered in **under 30 seconds** — without API tokens, CI/CD hooks, or overloaded forms.

---

## 1. Role Understanding & Pain Points

* **Avoid context switching:** Engineers work in their repositories, issue trackers, and pipelines. They should not have to maintain change IDs in commit messages or copy code reviews into an ITSM form.
* **No duplicate ticket system:** Code diffs and implementation details belong in the primary tools. SlimCAB only needs a short summary for other teams (*"What is changing and why?"*) plus one or more pasted `Reference Links`.
* **Mid-sprint capture:** Changes are often prepared days before the weekly CAB meeting. If engineers cannot quickly drop a link and title into a team draft, items get forgotten until the meeting.

---

## 2. Functional Requirements & UX Concepts

### 2.1 Global Quick Entry (`Quick Add`) Under 30 Seconds
* **Access:** Pressing the global `New Change (N)` button in the top bar or the keyboard shortcut `N` (when no input field is focused) opens a compact modal form.
* **Smart Defaults:**
  * `Submitting Team` defaults to the signed-in user's team.
  * The `Affected Systems` picker highlights the **systems owned by the user's team** (`Your Team Systems`) at the top, followed alphabetically by all remaining systems.
  * **One-click time window presets:** Chips such as `Tomorrow 06:00`, `Next Maintenance`, `Next Tuesday 07:00`, or `Next Week` populate start and default duration (30 minutes) in one click while keeping manual UTC editing available.

### 2.2 Minimal Required Fields + Progressive Disclosure
In its default collapsed state, the form displays only core fields (`Routine View`):
1. `Reference Links` (at the top: paste a URL to auto-suggest matching affected systems)
2. `Affected Systems` (1 to N equal systems, required)
3. `Title` (short descriptive title, required)
4. `Summary (What & Why)` (concise summary, required)
5. `Planned Window` (start/end UTC including quick presets; optional when saving as draft)

**Progressive Disclosure:**
Extended governance fields (`Downtime Duration`, `Rollback Capability`, `Rollback Plan`, `Test Status`, `Affected Sites`, `Stakeholders to Notify`, `Freeze Exception Reason`) stay collapsed behind `Additional Details` and **expand automatically** whenever any of the following apply:
* `Impact` is `BriefInterruption` or `MaintenanceWindow`,
* `Risk Level` is `High`,
* `Category` is `Emergency`,
* any selected system has `Criticality == Critical`,
* or the planned window overlaps a `HardFreeze`.

### 2.3 Generic Paste-and-Go Reference Links (`Reference Link`)
* **Vendor neutrality:** The UI uses strictly generic labels (`Reference Links`, `Paste ticket, pull request, or documentation URL`). No vendor-specific product names appear in the UI.
* **Fast entry:**
  * Developers paste a URL via `Ctrl+V` and press `Enter` or click `Add Link`.
  * An optional custom `Link Label` can be entered or derived automatically from local URL match rules.
* **Local URL Pattern Matching (Zero-Integration):**
  * `UrlMatchRule` entries in the system catalog (prefix or regex patterns, e.g., `*/mes/label-printing/*` -> system `MES-LABEL`) are evaluated **locally without outbound HTTP requests**.
  * Matches automatically add the corresponding system to `Affected Systems` and generate a readable short label (e.g., `PR #142` or `Item #4812`).
  * Any number of `Reference Links` can be attached to a change.

### 2.4 Team Drafts Under the Week
* **Quick draft (`Save as Draft`):** Developers can save a link, system, title, and summary as `Draft` at any point during the sprint — **without picking a time window yet**.
* **Drafts inbox:** `Changes -> Team Drafts` lists saved drafts (with a `My Team Only` filter toggle).
* **Pre-meeting scheduling:** Before the CAB meeting, a team member clicks `Schedule for CAB` on ready drafts, picks a time window preset, and saves them as `Scheduled`.

### 2.5 One-Click Cloning & Recurring Series (`Templates & Series`)
* **Duplicate (`Duplicate`):** Any past or current change can be cloned with one click, copying `Affected Systems`, `Category`, `ImpactLevel`, `RiskLevel`, `RollbackNotes`, `AffectedSites`, and `Title` into a fresh `Draft`.
* **Recurring Series (`Recurring Series`):** For predictable cycles (e.g., bi-weekly sprint releases or monthly patch days), teams configure recurring templates (`Weekly`, `BiWeekly`, `Monthly`) and generate upcoming drafts with one click or skip a single occurrence (`Skip Next`).

### 2.6 Live Conflict & Freeze Warnings
As soon as systems and a planned window are entered, the dialog checks live against existing data:
* **System overlap:** Simultaneous changes targeting the same affected system.
* **Dependency overlap:** Simultaneous changes on upstream or downstream systems in `SystemDependency`.
* **Freeze windows:** Overlapping `SoftWarning` or `HardFreeze` periods.
* Non-blocking for `SoftWarning` and parallel changes so routine work is not unnecessarily halted, while requiring a justification reason on `HardFreeze`.

### 2.7 Pull-Based Feedback Banner (No Email Spam)
* Instead of email reminders or chat bots, SlimCAB renders a compact banner at the top of the workspace listing team changes whose `PlannedEndUtc` has passed without a final outcome:
  * Each row offers three direct buttons (`Completed`, `Rolled Back`, `Reschedule`).
  * `Rolled Back` prompts for a brief rollback reason to keep quality and incident metrics accurate.

### 2.8 Passive Calendar & Automation Feeds (`.ics` & JSON)
* **iCalendar subscriptions (`/feeds/calendar.ics`):** Pull-based feeds filterable by team, system, site, or downtimes only. Protected by session auth or `Feeds:ReadOnlyToken` when `Feeds:AllowAnonymous = false`.
* **Read-only JSON feed (`/feeds/changes.json`):** Allows internal teams to build pull-based notifications or status boards without webhook management in SlimCAB.

---

## 3. Daily Developer Workflow (Summary)

1. **During development:** Copy ticket/PR URL -> press `N` -> paste URL (system auto-suggested) -> enter title + short summary -> `Save as Draft` (~10 seconds).
2. **Before CAB meeting:** Open `Team Drafts` -> click `Schedule for CAB` -> pick window preset -> review any conflict warning -> `Schedule` (~10 seconds).
3. **After deployment:** Open SlimCAB -> click `Completed` in the top banner (2 seconds).
