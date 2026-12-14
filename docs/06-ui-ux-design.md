# UI/UX Design System & Wording Guidelines

> **Core principles:** Calm dark appearance · English-only UI · Google Material Icons via MudBlazor exclusively · Zero emojis · Concise, non-technical wording free of AI clichés.

---

## 1. Visual Design System (MudBlazor Dark Theme)

The application uses a dark color palette (`SlimCabTheme`) tuned for daily team work, on-call night usage, and conference-room screen sharing.

### 1.1 Color Palette (Industrial Blue Design Tokens)

| Token / Role | Hex Value | Usage |
| :--- | :--- | :--- |
| `Background` | `#1B1F23` | Main application canvas |
| `Surface` | `#242A30` | Cards (`.slimcab-card`), dialogs, primary panels |
| `SurfaceInset` | `#1E2329` | Nested list rows (`.slimcab-inset`), form inputs |
| `SurfaceElevated` | `#2E3740` | Elevated panels (`.slimcab-elevated`), popovers, table headers, `Up Next` |
| `DrawerBackground` | `#15181C` | Left navigation drawer |
| `AppbarBackground` | `#15181C` | Top application bar |
| `LinesDefault` | `#46494C` | Crisp 1px dividers and card borders |
| `LinesStrong` | `#4C5C68` | Elevated borders, dialog frames, table header rules |
| `TextPrimary` | `#E8EAEB` | Primary copy and headings |
| `TextSecondary` | `#C5C3C6` | Metadata, labels, timestamps |
| `Secondary` | `#B8BDC2` | Secondary text tokens (`Color.Secondary`) |
| `Primary` | `#1985A1` | Primary actions (`New Change`, `Approve`, active tabs) |
| `Info` | `#6CAEC4` | Informational hints, `Standard` category, sync state |
| `Success` | `#5FB388` | `Approved`, `Completed`, confirmed teams |
| `Warning` | `#D4A04A` | `Needs Clarification`, `SoftFreeze`, maintenance windows, timebox > 80% |
| `Error` | `#D96B6B` | `Emergency`, `Rolled Back`, `HardFreeze`, `High` risk, incident flags |

### 1.2 Typography & Readability
* **Primary font:** Clean sans-serif interface typography served locally without external CDN calls.
* **Monospace font:** Used for UTC windows, system codes (`ERP-CORE`), IDs, and keyboard shortcut labels (`[N]`, `[A]`).
* **Spotlight scaling:** CAB Spotlight mode increases heading and summary sizing so items remain readable across conference rooms and screen shares.

---

## 2. Iconography (Google Material Icons Only)

No custom hand-drawn SVGs or emojis are permitted. Every icon comes from `MudBlazor.Icons.Material.Outlined` (or `Filled` for active states):

| Meaning / Element | Google Material Icon (`Icons.Material.Outlined.*`) |
| :--- | :--- |
| New Change (`New Change`) | `AddCircleOutline` |
| Team Drafts (`Draft`) | `EditNote` |
| Scheduled (`Scheduled` / `InReview`) | `Schedule` |
| Approved (`Approved`) | `ThumbUpOffAlt` or `Verified` |
| Completed (`Completed`) | `CheckCircle` |
| Rolled Back (`RolledBack`) | `Undo` |
| Deferred / Rescheduled (`Deferred`) | `EventRepeat` |
| Needs Clarification (`NeedsClarification`) | `QuestionAnswer` |
| Canceled (`Canceled`) | `Cancel` |
| Discussion Requested (`DiscussionRequested`) | `PanTool` |
| Emergency (`Emergency`) | `WarningAmber` or `ReportProblem` |
| Maintenance Window (`MaintenanceWindow`) | `Build` or `Timer` |
| Freeze Window (`FreezeWindow`) | `AcUnit` or `LockClock` |
| Dependency (`Dependency`) | `AccountTree` |
| Reference Link (`Reference Link`) | `Link` |
| Duplicate (`Duplicate`) | `ContentCopy` |
| Incident Lookup (`Incident Lookup`) | `ManageSearch` |
| Reports & Audit (`Reports & Audit`) | `Assessment` |
| Calendar (`Calendar`) | `CalendarMonth` |

---

## 3. Wording & Microcopy Standards

1. **English-only UI:** All navigation links, buttons, status badges, form labels, tooltips, validation messages, and CSV/PDF headers are written in English.
2. **Clear language for non-technical users:** Avoid internal jargon such as "Payload", "Race Condition", "Entity", "Circuit", or "Ingestion" in UI text. Prefer plain terms (`Summary`, `Affected Systems`, `Reference Link`, `Planned Window`, `Rollback Plan`).
3. **No AI clichés:** Avoid exaggerated or conversational filler (`"Great job!"`, `"Let's get started!"`, `"AI-powered"`, `"Seamlessly"`, `"No worries!"`). Keep messages factual and concise.
4. **Vendor neutrality:** Never hardcode third-party tracker or Git vendor names in UI labels; always use generic terms such as `Reference Link`.

### Concrete Do / Don't Examples

| Context | Avoid | Standard |
| :--- | :--- | :--- |
| Empty state (drafts) | *"Your draft inbox is sparkling clean! Start creating awesome changes."* | *"No drafts found. Press N to add a change."* |
| Reference link label | *"Paste issue tracker X or repo Y URL"* | *"Paste ticket, pull request, or documentation URL"* |
| Conflict warning | *"Warning! Collision detected in dependency graph!"* | *"Overlap detected: ERP-CORE has another change scheduled in this time window."* |
| Feedback banner | *"Hey team! Looks like you forgot to update these!"* | *"Pending feedback: 2 change(s) have passed their planned end time."* |
| Action button labels | *"Let's Ship It!"* / *"Magic Clone"* | *"Approve"* / *"Duplicate"* |
| Freeze validation error | *"Action aborted due to policy violation."* | *"This time window falls within a hard freeze period. Enter an exception reason to continue."* |

---

## 4. Navigation Structure & Layout Blueprint

### 4.1 Left Navigation Drawer
1. **Changes** (`Icons.Material.Outlined.ListAlt`) – Main workspace with `Upcoming`, `Team Drafts`, `Calendar`, `Action Required`, and `Recurring Series`.
2. **CAB Meeting** (`Icons.Material.Outlined.Groups`) – Moderation & live follow mode (`Spotlight Mode`, agenda list, context panel, past minutes).
3. **Incident Lookup** (`Icons.Material.Outlined.ManageSearch`) – Lookback search (24h/72h/7d + 1–2 hop dependencies).
4. **Reports & Audit** (`Icons.Material.Outlined.Assessment`) – KPI overview and CSV/PDF exports (read-only access for all signed-in roles).
5. **Catalog** (`Icons.Material.Outlined.Dns`) – Systems, dependencies, URL match rules, freeze windows, and sites.
6. **Settings** (`Icons.Material.Outlined.Settings`) – Teams, users/roles, passive feed URLs, sample data, and security audit log *(Admin only)*.

### 4.2 Core Layout Structure

```text
+-------------------------------------------------------------------------+
| [SlimCAB]  [Incident Lookup /]               [+ New Change (N)]  [User] |
+------------+------------------------------------------------------------+
| Changes    |  Pending Feedback Banner (overdue changes for user's team) |
| CAB Meeting|  [Change Title]  [Completed] [Rolled Back] [Reschedule]    |
| Incident   +------------------------------------------------------------+
| Reports    |                                                            |
| Catalog    |  Active page content                                       |
| Settings   |  (e.g., Changes table or CAB Spotlight + Context panel)    |
|            |                                                            |
+------------+------------------------------------------------------------+
```
