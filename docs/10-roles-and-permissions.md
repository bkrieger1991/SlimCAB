# Roles, Groups & Permissions

This document defines the SlimCAB authorization model, role hierarchy (`UserRole`), exact permission matrix verified against the codebase, and external group mapping via OpenID Connect (OIDC).

---

## 1. Separation Between Roles (`UserRole`) and Teams (`Team`)

SlimCAB separates **permissions** (what a user is allowed to do) from **organizational membership** (which team a user belongs to):

* **Role (`UserRole`):** Controls access across UI components, Razor pages, and HTTP endpoints via ASP.NET Core authorization policies (`AuthPolicies`). Each user holds exactly one role.
* **Team (`Team`):** Represents an engineering or operational team (e.g., *ERP & Finance*, *MES Production*, *Infrastructure*). Team membership grants **no elevated permissions**; it drives workflow ergonomics:
  * Default `Submitting Team` in the *New Change* dialog
  * Optional *My Team Only* filter in *Team Drafts*
  * Overdue team items shown in `PendingFeedbackBanner`
  * Team checklist tracking during CAB meetings (`Confirmed: No Changes`)

---

## 2. Role Overview & Inheritance Hierarchy

Roles are defined in `SlimCAB.Domain.Enums.UserRole` as an ascending hierarchy. Policies in `SlimCAB.Infrastructure.Auth.AuthPolicies` automatically include all higher roles:

| Role | Enum Value | Policy (`AuthPolicies`) | Included Roles | Typical Users |
| :--- | :---: | :--- | :--- | :--- |
| `Viewer` | `0` | `Viewer` | `Viewer`, `TeamMember`, `Moderator`, `Admin` | Auditors, quality management, leadership, read-only stakeholders |
| `TeamMember` | `1` | `TeamMember` | `TeamMember`, `Moderator`, `Admin` | Software developers, operations staff |
| `Moderator` | `2` | `Moderator` | `Moderator`, `Admin` | CAB meeting chairs, change managers |
| `Admin` | `3` | `Admin` | `Admin` | Platform and system administrators |

> **Rule:** Higher roles inherit every permission of lower roles. All application routes (except `/auth/login`, `/auth/access-denied`, `/auth/oidc-login`, `/auth/logout`, `/health`, `/Error`, and explicitly allowed anonymous feeds) require an authenticated session (`Viewer` or higher).

---

## 3. Detailed Permission Matrix

### 3.1 Changes, Drafts & Recurring Series (`/`, `/changes/{Id}`)

| Action / View | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| View *Upcoming*, *Team Drafts*, *Calendar*, *Action Required* | Yes | Yes | Yes | Yes |
| View change details, conflict alerts, and `Audit History` | Yes | Yes | Yes | Yes |
| Create change (`New Change`), save as draft, schedule & edit | No | Yes | Yes | Yes |
| Duplicate change (`Duplicate`) | No | Yes | Yes | Yes |
| Toggle `Discussion Requested` | No | Yes | Yes | Yes |
| Submit outcomes (`Completed`, `Rolled Back`, `Reschedule`) | No | Yes | Yes | Yes |
| Create recurring series, generate drafts, skip occurrence, archive | No | Yes | Yes | Yes |

### 3.2 CAB Meeting (`/cab-meeting`)

| Action / View | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| Follow live meeting in real time and view/copy past minutes | Yes | Yes | Yes | Yes |
| Toggle `Discussion Requested` live during an active meeting | No | Yes | Yes | Yes |
| Start meeting (`Start CAB Meeting`) and close meeting (`Close CAB Meeting`) | No | No | Yes | Yes |
| Navigate Spotlight items, use keyboard shortcuts (`J`, `K`, `A`, `C`, `D`, `F`, `Space`), pause timer | No | No | Yes | Yes |
| Record decisions (`Approve`, `Park for Clarification`, `Defer`, `Reject`) & conditions/notes | No | No | Yes | Yes |
| Bulk-approve unflagged standard changes (`Approve All Remaining`) | No | No | Yes | Yes |
| Confirm team checklist (`Confirm 0` / `Confirmed: No Changes`) | No | No | Yes | Yes |

> **Four-Eyes Principle Exception:** When `Security:EnforceFourEyesPrinciple = true` is enabled, neither `Moderator` nor `Admin` may approve a `Normal` or `Emergency` change they created themselves. `Standard` changes are exempt from this restriction.

### 3.3 Incident Lookup (`/incident-lookup`)

| Action / View | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| Search changes by window, system (including 1–2 hop dependencies), site, and text | Yes | Yes | Yes | Yes |
| Flag a change as an incident cause (`Flag as Incident Cause`) | No | Yes | Yes | Yes |

### 3.4 Reports, Exports & Feeds (`/reports`, `/api/*`, `/feeds/*`)

| Action / Endpoint | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| View and filter KPI dashboard (`/reports`) | Yes | Yes | Yes | Yes |
| Download CSV report (`/api/reports/csv`), PDF report (`/api/reports/pdf`), single-change audit (`/api/changes/{id}/audit.csv`) | Yes | Yes | Yes | Yes |
| Fetch iCalendar (`/feeds/calendar.ics`) and JSON (`/feeds/changes.json`) feeds | See note | See note | See note | See note |

> **Feed Access Note:** With the default `Feeds:AllowAnonymous = false`, `/feeds/*` requires either an authenticated session (any role) or a matching `token` query parameter (`Feeds:ReadOnlyToken`). Only when `Feeds:AllowAnonymous = true` and `Feeds:ReadOnlyToken` is empty are feeds accessible anonymously. Every export via `/api/reports/*` or `/api/changes/*/audit.csv` writes a `ReportExported` event to the audit log.

### 3.5 System Catalog (`/catalog`)

| Action / View | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| View systems, dependencies, URL match rules, freeze windows, and sites | Yes | Yes | Yes | Yes |
| Create, edit, archive, or delete systems, dependencies, URL rules, freezes, and sites | No | No | No | Yes |

### 3.6 Administration (`/settings`)

Protected by `[Authorize(Policy = AuthPolicies.Admin)]` (`Admin` only):

* Create and archive teams
* Create local users, toggle account active status, and assign roles
* Inspect the security audit log (`Security` tab)
* View security posture and copy passive feed URLs
* Trigger sample evaluation data seeding (`Sample Data`)

### 3.7 Account Password Management (`/auth/change-password`)

* Any signed-in user with a local account (`IsLocalAccount = true`) can change their own password at `/auth/change-password`.
* Local password changes are disabled for OIDC-provisioned accounts (passwords are managed by the Identity Provider).

---

## 4. External Groups & OIDC Role Mapping

When OIDC is enabled (`Auth:Mode` = `Oidc` or `Hybrid`), SlimCAB reads group/role claims on sign-in and maps them to `UserRole` via `Auth:Oidc:GroupToRoleMapping`:

```json
{
  "Auth": {
    "Mode": "Oidc",
    "Oidc": {
      "Authority": "https://sso.example.internal/realms/it",
      "ClientId": "slimcab",
      "ClientSecret": "",
      "RoleClaimType": "groups",
      "NameClaimType": "name",
      "DefaultRole": "TeamMember",
      "GroupToRoleMapping": {
        "cab-admins": "Admin",
        "cab-moderators": "Moderator",
        "engineering-teams": "TeamMember",
        "qm-audit-readonly": "Viewer"
      }
    }
  }
}
```

### Resolution Rules (`ResolveHighestRole`)

1. SlimCAB inspects all claims matching `Auth:Oidc:RoleClaimType` (default: `"groups"`).
2. Each claim value is matched case-insensitively against `GroupToRoleMapping`.
3. If a user belongs to **multiple** mapped groups, the **highest role** wins (`Admin` > `Moderator` > `TeamMember` > `Viewer`).
4. If no mapped group matches, the user receives `DefaultRole` (default: `TeamMember`; set `"Viewer"` for stricter least-privilege defaults).
5. Team assignment (`TeamId`) is managed explicitly by an `Admin` under **Settings -> Users**.

---

## 5. Cross-Cutting Governance Controls

* **Immutable audit log:** No role — including `Admin` — can modify or delete `AuditEvents` entries. Lifecycle changes, approvals, role updates, failed logins, account lockouts, and report exports are strictly append-only and emitted as structured `stdout` logs.
* **No hard deletion of changes or catalog records:** Changes use `Canceled` status and catalog items use `IsActive = false` so historical audit references remain intact.
* **Immediate session invalidation (`SecurityStamp`):** Changing a user's role or deactivating an account rotates their `SecurityStamp`, invalidating existing cookie sessions on the next request.
