# GDPR (DSGVO), Privacy & Works Council (BetrVG) Compliance Guide

> **Objective:** This document gives Data Protection Officers (DPO / DSB), IT Security teams, and Works Councils (*Betriebsrat*) a factual, code-verified overview of personal data processing, technical and organizational measures (TOMs), retention & anonymization controls, outbound network behavior, and employee-monitoring safeguards in **SlimCAB**.

---

## 1. Personal Data Inventory (Art. 30 GDPR Support)

SlimCAB processes only the minimal business contact and accountability data required to coordinate IT changes, run Change Advisory Board (CAB) meetings, and satisfy change-management audit requirements (`ISO 27001 A.8.32` / `VDA ISA 5.2.6`).

| Data Category | Storage Table / Location | Fields Stored | Purpose & Legal Basis (Typical) |
| :--- | :--- | :--- | :--- |
| **User Accounts** | `AppUsers` | `Username`, `DisplayName`, `Email`, `ExternalSubject` (OIDC `iss\|sub`), `TeamId`, `Role`, `IsActive`, `PasswordHash` (PBKDF2, local only), `FailedLoginAttempts`, `LockoutEndUtc`, `SecurityStamp` | Authentication, RBAC authorization, team ownership (Art. 6(1)(b)/(f) GDPR) |
| **Change Accountability** | `ChangeRequests`, `ChangeComments` | `CreatedByUserId`, `AuthorDisplayName`, `AuthorTeamName`, free-text `Summary` / `RollbackNotes` / `StakeholdersToNotify` / `Body`, reference URLs | IT change coordination & incident traceability (Art. 6(1)(f) GDPR) |
| **Audit & Governance Log** | `AuditEvents` (append-only) | `ActorUserId`, `ActorDisplayName`, `ActorTeamName`, `EventType`, `EntityType`, `EntityId`, `OccurredAtUtc`, `Summary`, `DetailsJson` | Tamper-resistant change & security audit trail (Art. 6(1)(c)/(f) GDPR, ISA 5.2.5/5.2.6) |
| **Structured Runtime Logs** | `stdout` (JSON in Production) | `EventType`, `Actor` (username), `Team`, `ClientIp`, `TraceId`, `Summary` | SIEM ingestion, brute-force & anomaly detection |
| **External Credentials** | `ExternalIntegrations`, `InboundApiKeys` | Service account username (optional), Data-Protection-encrypted API token / masked hint; SHA-256 hash + prefix for inbound API keys | Optional read-only pull or push change registration |

### Browser Storage & Cookies

SlimCAB sets **no tracking, analytics, advertising, or third-party cookies** and loads **zero external CDNs or Google Fonts**:

| Mechanism | Name / Key | Purpose | Retention |
| :--- | :--- | :--- | :--- |
| HTTP Cookie (`HttpOnly`, `SameSite=Lax`) | `.AspNetCore.Cookies` | Authenticated user session | Session-only by default (`PersistentSessions=false`), sliding timeout (`60 min`), absolute ceiling (`480 min`) |
| HTTP Cookie (`HttpOnly`) | `.AspNetCore.Antiforgery.*` | CSRF protection for forms & logout | Browser session |
| `localStorage` | Guide tip preference key (`slimcab:*`) | Remembers per-user UI help-tip toggle | Client browser until cleared |

---

## 2. Outbound Network Matrix

By default (no external integrations configured), **SlimCAB makes zero outbound API calls** — except to your configured corporate **OIDC Identity Provider** when `Auth:Mode` is `Oidc` or `Hybrid`.

| Destination | When Active | Protocol & Controls |
| :--- | :--- | :--- |
| Configured OIDC IdP (`Auth:Oidc:Authority`) | Only when `Auth:Mode` = `Oidc` or `Hybrid` | HTTPS (`Authorization Code + PKCE`, `SaveTokens=false`) |
| Configured External Change Source (`Settings -> External Integrations`) | **Opt-in only** (none configured by default) | HTTPS only (`AllowInsecureHttp=false`), read-only API tokens encrypted at rest, redirects disabled, DNS-rebinding SSRF filter blocking loopback/link-local/IMDS IPs, auto-pause after 3 auth failures |
| Third-party CDNs / Telemetry / Analytics | **Never** | All UI assets (MudBlazor, CSS, JS) are served locally from the container |

---

## 3. Data Deletion, Anonymization & Retention (Art. 5(1)(e), Art. 17 GDPR)

SlimCAB distinguishes between **operational change accountability** (which typically requires 3–7 years of audit traceability) and **transient authentication/session logs** or **departed employee identities**.

### 3.1 GDPR User Anonymization (`Settings -> Users & Roles`)
Administrators can permanently anonymize any local or SSO user account (except their own account or the last active Administrator):
- Replaces `Username` with `anonymized-<8-char-tag>` and `DisplayName` with `Former User (<8-char-tag>)`.
- Erases `Email`, `ExternalSubject`, `PasswordHash`, `TeamId`, `LockoutEndUtc`, and `FailedLoginAttempts`.
- Marks the account inactive (`IsActive = false`) and rotates `SecurityStamp` (immediately ending active sessions).
- Updates `AuditEvents.ActorDisplayName` and `ChangeComments.AuthorDisplayName` to `Former User (<8-char-tag>)` so historical change records remain referentially intact without retaining the individual's identity.
- Writes an `AuditEventType.UserAnonymized` entry containing no personal data.

### 3.2 Authentication/Session Log Retention (`Security:AuthAuditRetentionDays`)
Set `Security__AuthAuditRetentionDays` (e.g. `90` or `365`) to automatically purge expired transient authentication events:
- **Purged event types only:** `LoginSucceeded`, `LoginFailed`, `Logout`, `AccountLockedOut`.
- **Preserved event types:** All change lifecycle, approval, CAB meeting, incident, catalog, user-admin, and export audit records remain untouched.
- Executes automatically every 24 hours via `AuthLogRetentionHostedService` and can also be triggered manually under **Settings -> Security & Audit**.
- Each cleanup run writes an `AuditEventType.AuthLogsPurged` event documenting the deleted count and cutoff date.

> **Note:** Configure matching retention periods in your downstream **SIEM / log aggregation platform** for `stdout` container logs and define backup rotation schedules so erased identities expire from backup archives on a documented cycle.

---

## 4. Technical & Organizational Measures (TOMs, Art. 32 GDPR)

| Art. 32 GDPR Objective | Control in SlimCAB |
| :--- | :--- |
| **Confidentiality & Access Control** | Deny-by-default auth, 4-tier hierarchical RBAC (`Viewer` < `TeamMember` < `Moderator` < `Admin`), team-ownership scoping for `TeamMember`, fail-closed server-side authorization guards, Admin Lock/Unlock for both Local and SSO accounts, optional `BootstrapSetupToken`, `Feeds:AllowAnonymous=false` default. |
| **Encryption in Transit & at Rest** | TLS 1.2/1.3 via reverse proxy (`ForwardedHeaders` + `TrustedProxies`/`TrustedNetworks`), `HSTS`, `RequireSecureCookies=true`, salted PBKDF2 password hashing, SHA-256 hashed inbound API keys, Data Protection key directory (`chmod 700 /data/keys`) with optional X.509 certificate key wrapping (`Security:DataProtectionCertificatePath`). |
| **Integrity & Traceability** | Append-only `AuditEvents` table (no edit/delete UI or API for any role), immutable CAB meeting minute snapshots, optional Four-Eyes approval enforcement, CSV formula-injection neutralization, URL allowlisting & CSP headers. |
| **Availability & Resilience** | Non-root container (`USER app`), `cap_drop: ALL`, `no-new-privileges:true`, rate limiting on `/auth/*`, `/api/integrations/ingest`, `/feeds/*`, and `/api/reports/*`, `/health` probe, SQLite WAL online backup / `pg_dump`. |

---

## 5. Works Council / Employee Monitoring Notes (§ 87 Abs. 1 Nr. 6 BetrVG)

When deploying SlimCAB in Germany, organizations should transparently address Works Council review points:

1. **No Individual Performance Scoring or Productivity KPIs:** All KPIs on `/reports` (`Total Changes`, `Change Failure Rate`, `Emergency Ratio`, `Freeze Exceptions`, `Feedback Completion`, `Average Lead Time`, `Closed CAB Meetings`) are aggregated strictly at the **system, site, team, or organization level** — never per individual employee.
2. **Purpose Limitation of Logs:** Authentication events (`LoginSucceeded`, `LoginFailed`, `AccountLockedOut`, `Logout`) serve **IT security and abuse prevention only** and can be automatically purged independently of change-management records via `Security:AuthAuditRetentionDays`.
3. **No Continuous Tracking / Surveillance:** SlimCAB records explicit governance actions (creating/editing a change, approving a change, posting a comment, running an export). It does **not** record keystrokes, screen activity, mouse movements, idle time, or reading behavior.
4. **Role-Based Visibility:** Only `Admin` users can open `/settings/security` to inspect authentication and admin audit logs. Regular `Viewer`, `TeamMember`, and `Moderator` users cannot browse security login logs.
5. **Recommended Governance Practice:** Document in your internal operating agreement (*Betriebsvereinbarung*) the configured `AuthAuditRetentionDays`, who holds the `Admin` role, and that change-history records are used solely for IT service stability, incident root-cause lookup, and external ISO/TISAX audits.
