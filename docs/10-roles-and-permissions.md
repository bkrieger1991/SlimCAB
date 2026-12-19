# Roles, Groups & Permissions

This document defines the SlimCAB authorization model, role hierarchy (`UserRole`), exact permission matrix verified against the codebase, and external group mapping via OpenID Connect (OIDC).

---

## 1. Separation Between Roles (`UserRole`) and Teams (`Team`)

SlimCAB separates **permissions** (what a user is allowed to do) from **organizational membership** (which team a user belongs to):

* **Role (`UserRole`):** Controls access across UI components, Razor pages, and HTTP endpoints via ASP.NET Core authorization policies (`AuthPolicies`). Each user holds exactly one role.
* **Team (`Team`):** Represents an engineering or operational team (e.g., *ERP & Finance*, *MES Production*, *Infrastructure*).
  * **Team-Ownership Scoping for `TeamMember`:** Users with the `TeamMember` role can only create, edit, schedule, record outcomes for, and manage change templates belonging to **their own assigned team** (enforced both in the UI and server-side in `ChangeCommandService` and `ChangeTemplateService`). A `TeamMember` without an assigned team cannot create new changes or templates until an administrator assigns a team.
  * **Cross-Team Operations:** `Moderator` and `Admin` users can create, edit, schedule, and manage changes and templates for any team. Cross-team comments, `Discussion Requested` flagging, and `Flag as Incident Cause` remain available to all `TeamMember`+ users, and `Duplicate` creates the new draft under the acting `TeamMember`'s own team.
  * **Workflow Ergonomics:**
    * Locked/pre-filled `Submitting Team` in the *New Change* dialog for `TeamMember` users (selectable across all teams for `Moderator`/`Admin`)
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

### 3.1 Changes, Drafts & Templates (`/`, `/changes/{Id}`)

| Action / View | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| View *Upcoming*, *Team Drafts*, *Calendar*, *Action Required*, *Templates*, comments | Yes | Yes | Yes | Yes |
| View change details, conflict alerts, and `Audit History` | Yes | Yes | Yes | Yes |
| Create change (`New Change` / `Use Template`), save as draft, schedule & edit | No | Own team | All teams | All teams |
| Duplicate change (`Duplicate` -> new draft) | No | Into own team | Yes | Yes |
| Add persistent comments (with optional admin-managed snippets) | No | Yes | Yes | Yes |
| Toggle `Discussion Requested` | No | Yes | Yes | Yes |
| Submit outcomes (`Completed`, `Rolled Back`, `Reschedule`) | No | Own team | All teams | All teams |
| Create, edit, and archive change templates | No | Own team | All teams | All teams |
| Claim unassigned imported drafts (`Claim for My Team`) | No | Into own team | Yes | Yes |
| Trigger manual external source sync (`Sync Now`, 30s cooldown) | No | Yes | Yes | Yes |

### 3.2 CAB Meeting (`/cab-meeting`)

| Action / View | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| Follow live meeting in real time, view checklist/comments, and view/copy past minutes | Yes | Yes | Yes | Yes |
| Toggle `Request Discussion` live during an active meeting | No | Yes | Yes | Yes |
| Add persistent comments live during an active meeting | No | Yes | Yes | Yes |
| Start meeting (`Start CAB Meeting`, optional timebox) and close meeting (`Close Meeting`) | No | No | Yes | Yes |
| Navigate Spotlight items, edit focused change (`E`), check system checklist items, keyboard shortcuts (`J`, `K`, `E`, `A`, `C`, `D`, `Space`) | No | No | Yes | Yes |
| Record decisions (`Approve`, `Clarify` with required comment & teams, `Defer`) | No | No | Yes | Yes |
| Bulk-approve unflagged standard changes (`Approve Remaining Standard`) | No | No | Yes | Yes |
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
| Push change via inbound ingestion endpoint (`POST /api/integrations/ingest`) | Scoped API Key (`Authorization: Bearer` or `X-Api-Key`, `60 req/min`) | — | — | — |

> **Feed Access Note:** With the default `Feeds:AllowAnonymous = false`, `/feeds/*` requires either an authenticated session (any role) or a matching `token` query parameter (`Feeds:ReadOnlyToken`). Only when `Feeds:AllowAnonymous = true` and `Feeds:ReadOnlyToken` is empty are feeds accessible anonymously. Every export via `/api/reports/*` or `/api/changes/*/audit.csv` writes a `ReportExported` event to the audit log.

### 3.5 System Catalog (`/catalog`)

| Action / View | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| View systems, dependencies, URL match rules, freeze windows, and sites | Yes | Yes | Yes | Yes |
| Create, edit, archive, or delete systems, dependencies, URL rules, freezes, and sites | No | No | No | Yes |

### 3.6 Administration (`/settings/{section}`)

Protected by `[Authorize(Policy = AuthPolicies.Admin)]` (`Admin` only), organized into vertical navigation categories:

* **Organization:** Create, edit, and archive teams (`teams`) and reusable `Comment Snippets` (`snippets`)
* **Access & Identity (`users`):** Create local users, assign roles/teams, **lock or unlock both local and SSO (OIDC) accounts** (immediately revoking sessions via `SecurityStamp` rotation), clear temporary brute-force lockouts, reset local passwords (forcing change on next login), revoke active sessions, and permanently anonymize users under GDPR Art. 17
* **Integrations & Feeds:** Configure, test/preview, rotate encrypted API tokens for, resume, and archive external change source integrations; issue/revoke SHA-256-hashed inbound API keys (`integrations`); copy passive feed URLs (`feeds`)
* **Security & Compliance (`security`):** Review expanded security posture, trigger manual auth-log retention cleanup (when `Security:AuthAuditRetentionDays > 0`), and inspect the immutable security audit log
* **System (`sample-data`, dev/opt-in only):** Trigger sample evaluation data seeding

### 3.7 Account Password Management (`/auth/change-password`)

* Any signed-in user with a local account (`IsLocalAccount = true`) can change their own password at `/auth/change-password`.
* Local password changes are disabled for OIDC-provisioned accounts (passwords are managed by the Identity Provider).

---

## 4. External Groups, OIDC Flow & Azure App Registration Example

When OIDC is enabled (`Auth:Mode` = `Oidc` or `Hybrid`), SlimCAB authenticates users via standard **Authorization Code + PKCE**:

1. **Sign-in & Redirect:** An unauthenticated visitor is routed to `/auth/login` and redirected to the Identity Provider via `/auth/oidc-login`.
2. **IdP Access & Conditional Checks:** The Identity Provider verifies user credentials, MFA, Conditional Access, and whether the user is assigned access to the registered application.
3. **Callback (`/signin-oidc`) & Provisioning (`OnTokenValidated`):**
   * SlimCAB exchanges the authorization code server-side for tokens (`MapInboundClaims = false`, preserving exact JWT claim names such as `roles` and `groups`).
   * It resolves `sub`, `NameClaimType`, `EmailClaimType`, optional `TeamClaimType`, and determines the role via `ResolveHighestRole`.
   * On first login, a local `AppUser` record is automatically provisioned (Just-in-Time) linked to `ExternalSubject`; on subsequent logins, display name and email are updated.

### 4.1 Resolution Rules (`ResolveHighestRole`)

1. SlimCAB inspects all claims matching `Auth:Oidc:RoleClaimType` (default: `"groups"`).
2. Each claim value is matched case-insensitively against `Auth:Oidc:GroupToRoleMapping`.
3. If a user belongs to **multiple** mapped groups or app roles, the **highest role** wins (`Admin` > `Moderator` > `TeamMember` > `Viewer`).
4. If no mapped claim matches, the user receives `Auth:Oidc:DefaultRole` (default: `TeamMember`; set `"Viewer"` for stricter least-privilege defaults).
5. If `GroupToRoleMapping` is non-empty, `user.Role` is synced on every OIDC login (even on the very first login — no automatic `Admin` promotion occurs when role mappings are configured). Any synchronized role change rotates `SecurityStamp` and writes a `RoleChanged` audit event. If `GroupToRoleMapping` is empty (`{}`), the first user signing in becomes `Admin` if no active admin exists; subsequent users receive `DefaultRole` on first login and roles assigned manually under **Settings -> Users & Roles** are preserved.

### 4.2 Role Assignment Patterns (Azure App Registration Example)

#### Option A: App Roles in the App Registration (`roles` claim, recommended)
Define App Roles (`SlimCAB.Admin`, `SlimCAB.Moderator`, `SlimCAB.TeamMember`, `SlimCAB.Viewer`) in the Azure App Registration and assign users/groups under Enterprise Applications -> Users and groups. These values are emitted in the `roles` claim without security-group token size limits:

```json
{
  "Auth": {
    "Mode": "Oidc",
    "Oidc": {
      "Authority": "https://login.microsoftonline.com/<TENANT-ID>/v2.0",
      "ClientId": "<APPLICATION-CLIENT-ID>",
      "ClientSecret": "<CLIENT-SECRET>",
      "Scopes": [ "openid", "profile", "email" ],
      "NameClaimType": "name",
      "EmailClaimType": "preferred_username",
      "RoleClaimType": "roles",
      "DefaultRole": "Viewer",
      "GroupToRoleMapping": {
        "SlimCAB.Admin": "Admin",
        "SlimCAB.Moderator": "Moderator",
        "SlimCAB.TeamMember": "TeamMember",
        "SlimCAB.Viewer": "Viewer"
      }
    }
  }
}
```

#### Option B: Security Groups (`groups` claim)
When enabling directory security groups under **Token configuration -> Add groups claim**, set `"RoleClaimType": "groups"`. Note that directory group claims emit **group Object IDs (GUIDs)** rather than display names, so `GroupToRoleMapping` must map the group GUIDs (`"<group-object-guid>": "Moderator"`).

#### Option C: IdP Controls Access Only, Roles Managed Inside SlimCAB
If the Enterprise Application only controls who can sign in and roles should be administered inside SlimCAB:
* Leave `"GroupToRoleMapping": {}` empty and set `"DefaultRole": "TeamMember"` (or `"Viewer"`).
* Run initially with `"Auth:Mode": "Hybrid"` so an administrator can promote the first OIDC user to `Admin` under **Settings -> Users**, then switch to `"Oidc"` if local login is not needed.

#### Azure App Registration Practical Checklist
* **Web Redirect URI:** Register `https://<your-slimcab-host>/signin-oidc`.
* **Email / UPN Claim:** Set `"EmailClaimType": "preferred_username"` (or configure the optional `email` claim in Token configuration).
* **Supply secrets securely:** Pass `Auth__Oidc__ClientSecret` via environment variables or `Auth__Oidc__ClientSecret_FILE` (Docker secret).

---

## 5. Cross-Cutting Governance Controls

* **Immutable audit log:** No role — including `Admin` — can modify or delete `AuditEvents` entries. Lifecycle changes, approvals, role updates, failed logins, account lockouts, and report exports are strictly append-only and emitted as structured `stdout` logs.
* **No hard deletion of changes or catalog records:** Changes use `Canceled` status and catalog items use `IsActive = false` so historical audit references remain intact.
* **Immediate session invalidation (`SecurityStamp`):** Changing a user's role or deactivating an account rotates their `SecurityStamp`, invalidating existing cookie sessions on the next request.
