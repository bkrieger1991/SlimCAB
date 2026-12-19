# TISAX Compliance (VDA ISA 6.0) & Self-Hosting Hardening Guide

> **Objective:** This guide explains how small and medium-sized enterprises (SMEs) and internal IT departments can deploy and configure **SlimCAB** for self-hosting to support requirements from **TISAX (VDA ISA 6.0, Assessment Levels AL2 & AL3)** and **ISO/IEC 27001** during audits.

---

## 1. Context in a TISAX Assessment

Individual software products do not receive standalone TISAX certification; the assessment covers the organization's **Information Security Management System (ISMS)** and real-world site operations. For an IT governance tool, auditors verify that the application:
1. introduces no avoidable findings (no hardcoded default passwords, no unintended anonymous endpoints, brute-force and session controls in place),
2. provides tamper-resistant records for **Change Management (`ISA 5.2.6`)** and **Logging (`ISA 5.2.5`)**,
3. integrates into existing **Identity (OIDC + MFA)**, **SIEM**, and **Backup** processes.

---

## 2. VDA ISA 6.0 Control Mapping

| VDA ISA 6.0 Control | Requirement (Summary) | Implementation in SlimCAB | Audit Evidence |
| :--- | :--- | :--- | :--- |
| **ISA 1.3.4 / 4.1.1** | Need-to-know & access protection for internal system info | `Feeds:AllowAnonymous = false` by default; UI, APIs, and feeds require authentication or a high-entropy `ReadOnlyToken`. | `appsettings.json` / env configuration + `Settings -> Security` posture view. |
| **ISA 4.1.2** | Strong authentication, password policy, brute-force defense, session timeouts | Standard OIDC (with MFA at the IdP); for local accounts: `/auth/setup` initialization (optionally gated via `Security:BootstrapSetupToken`), >= 12-char complexity policy, unified login error message (no username enumeration), login rate limiting (`10 req/min/IP`), account lockout (`5` failures / `15 min`), `SecurityStamp` validation, sliding idle timeout (`60 min`), absolute session ceiling (`480 min`), session-only cookies (`PersistentSessions=false`). | `Settings -> Security & Audit`, `AuditEvent` log (`LoginFailed`, `AccountLockedOut`, `PasswordChanged`, `SessionsRevoked`). |
| **ISA 4.1.3** | Timely revocation of access rights (offboarding / role changes) | Central offboarding via OIDC IdP; admins can **lock/unlock both Local and SSO (OIDC) accounts** immediately, revoke sessions, or anonymize departed users under GDPR Art. 17 — all rotating `SecurityStamp` immediately. OIDC `GroupToRoleMapping` syncs roles and emits `RoleChanged` events. | `AuditEvent` (`AccountLockedByAdmin`, `AccountUnlockedByAdmin`, `SessionsRevoked`, `UserAnonymized`, `RoleChanged`). |
| **ISA 5.2.1 / 5.3.1** | Vulnerability & patch management | [SECURITY.md](../SECURITY.md), pinned base images (`dotnet/aspnet:10.0`), no third-party CDNs, NuGet audit build gate (`Directory.Build.props`), Trivy CRITICAL/HIGH gate scanning the exact image pushed to GHCR, SPDX SBOM artifact, [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md). | [SECURITY.md](../SECURITY.md), CI/SBOM artifacts & [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md). |
| **ISA 5.2.2 / 5.2.4** | Transport encryption, hardening & secrets management | Configurable `ForwardedHeaders` (`TrustedProxies`/`TrustedNetworks`/`TrustAllProxies`) for TLS-terminating reverse proxies, `HSTS`, `RequireSecureCookies = true`, dynamic OIDC-aware CSP (`form-action`), HTTP security headers (`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`), `chmod 700 /data/keys` with optional X.509 certificate wrapping (`Security:DataProtectionCertificatePath`), HTTPS-only outbound integrations with DNS-rebinding SSRF filtering, `*_FILE` secrets. | Reverse proxy config, Compose files, `Settings -> Security & Audit` & `Settings -> External Integrations`. |
| **ISA 5.2.5** | Security event logging | Append-only `AuditEvent` table + structured JSON logs to `stdout` (default in Production, `Logging:UseJsonConsole`) including `ClientIp` and `TraceId` (logins, failures, lockouts, admin lock/unlock, password resets, anonymizations, role syncs, failed feed/API-key auth attempts, integration token rotations, auth auto-pauses, external change imports, exports, approvals). | `Settings -> Security & Audit` & SIEM forwarding. |
| **ISA 5.2.6** | Controlled change management & segregation of duties | Categories (`Standard` / `Normal` / `Emergency`), freeze windows with mandatory exception reasons, CAB meeting minutes, optional four-eyes enforcement (`Security:EnforceFourEyesPrinciple = true`, preserved across external imports by matching PR/ticket author identity or assigning an inactive system actor). | `Reports & Audit` (PDF/CSV), change history, CAB minutes. |
| **ISA 5.2.7** | Backup & recovery | Consistent online backups via `sqlite3 .backup` or `pg_dump`; separated persistent volume (`/data`). | Backup scripts & restore test logs. |

---

## 3. Production Hardening Baseline (AL2 / AL3)

### 3.1 Authentication: Prefer OIDC + MFA
For production deployments, run SlimCAB with `Auth:Mode = "Oidc"` (or `"Hybrid"` with a restricted break-glass local admin):
* Enforce **Multi-Factor Authentication (MFA)** in your corporate Identity Provider.
* Map external groups to `Viewer`, `TeamMember`, `Moderator`, and `Admin` via `Auth:Oidc:GroupToRoleMapping` (see [10-roles-and-permissions.md](10-roles-and-permissions.md)).
* When `Auth:Mode = "Local"` or `"Hybrid"` is used:
  * No default administrator password exists in configuration. On first startup (when no active `Admin` account exists in the database), SlimCAB automatically enters **Initialize Mode**:
    * **Local mode:** `/auth/login` redirects to `/auth/setup`, allowing creation of the initial local administrator account (enforcing the 12-character password policy and CSRF protection). Set `Security__BootstrapSetupToken` (or `Security__BootstrapSetupToken_FILE`) to require a one-time setup token during initialization (leave empty for zero-friction POC setups). Once created, `/auth/setup` is permanently locked.
    * **OIDC mode:** When `Auth:Oidc:GroupToRoleMapping` is **empty**, the very first user who signs in via Single Sign-On is automatically provisioned as `Admin` (POC/standalone ease). When `GroupToRoleMapping` is **configured**, SlimCAB strictly respects the mapped IdP role even on first login (no automatic admin elevation).
    * **Hybrid mode:** Both `/auth/setup` and SSO initialization are available until the first active `Admin` account exists.

### 3.2 Reverse Proxy, TLS & Cookies
SlimCAB runs behind an internal TLS-terminating reverse proxy:
* Enforce **TLS 1.2 / TLS 1.3** at the reverse proxy.
* Configure production environment variables:
  ```env
  Security__RequireSecureCookies=true
  Security__SessionTimeoutMinutes=60
  Security__AbsoluteSessionTimeoutMinutes=480
  Security__PersistentSessions=false
  Security__EnforceFourEyesPrinciple=true
  Security__BootstrapSetupToken_FILE=/run/secrets/setup_token
  Security__TrustedProxies__0=172.18.0.10
  # or CIDR: Security__TrustedNetworks__0=172.16.0.0/12
  # (for simple Docker/POC proxies only: Security__TrustAllProxies=true)
  Security__AuthAuditRetentionDays=180
  Security__DataProtectionKeysPath=/data/keys
  # Optional X.509 certificate wrapping for Data Protection keys at rest:
  # Security__DataProtectionCertificatePath=/run/secrets/dp-keys.pfx
  # Security__DataProtectionCertificatePassword_FILE=/run/secrets/dp-keys-password
  Logging__UseJsonConsole=true
  AllowedHosts=cab.internal.example.com
  ```
* `UseForwardedHeaders()` honors `X-Forwarded-For` and `X-Forwarded-Proto` from loopback by default (zero-config POC) and from your configured `TrustedProxies` / `TrustedNetworks` (or `TrustAllProxies=true`) so per-client IP rate limiting and OIDC HTTPS redirect URIs work accurately behind reverse proxies.
* **Single-Instance Operational Scope:** Live CAB meeting synchronization (`InMemoryMeetingSyncService`) uses in-memory pub/sub. Run a **single container replica** per instance (backed by SQLite or PostgreSQL); horizontal multi-replica scaling is not supported without adding a distributed backplane.

### 3.3 Docker Secrets (`*_FILE`) Instead of Plaintext Env Vars
All sensitive settings support the `_FILE` suffix convention:
* `Database__ConnectionString_FILE=/run/secrets/db_conn`
* `Auth__Oidc__ClientSecret_FILE=/run/secrets/oidc_secret`
* `Feeds__ReadOnlyToken_FILE=/run/secrets/feed_token`
* `Security__BootstrapSetupToken_FILE=/run/secrets/setup_token`
* `Security__DataProtectionCertificatePassword_FILE=/run/secrets/dp_keys_password`

### 3.4 Feeds, External Integrations & Network Exposure
* Keep `Feeds:AllowAnonymous = false` (default) in regulated environments.
* If calendar clients need `.ics` access, generate a random token (`openssl rand -hex 32`) and provide it via `Feeds__ReadOnlyToken` or `Feeds__ReadOnlyToken_FILE`.
* **External Change Source Integrations (`Settings -> Integrations`):**
  * **Encrypted tokens at rest:** API tokens are encrypted via ASP.NET Core Data Protection (`SlimCAB.ExternalIntegrations.Credentials.v1`) and are never returned in plaintext to the browser, API DTOs, or logs.
  * **Least-privilege read-only scopes:** Issue dedicated service tokens with read-only scopes (`Pull requests: Read` / `Code: Read` / `Browse Projects`).
  * **Outbound HTTPS & SSRF guardrails:** Keep `Integrations:AllowInsecureHttp = false` and `Integrations:AllowLoopbackHosts = false` in production. `SafeExternalHttpClientFactory` disables HTTP redirects (`AllowAutoRedirect = false`) and blocks loopback, link-local, and cloud-metadata IP ranges (`169.254.0.0/16`, `100.100.100.200`, `fe80::/10`) at DNS connection time.
  * **AD/LDAP lockout protection:** Automatic polling pauses after 3 consecutive HTTP `401`/`403` responses (`AutoPausedAuthError`) so expired service tokens cannot lock out corporate directory accounts.
* **Inbound Change Ingestion API (`POST /api/integrations/ingest`):**
  * **One-way SHA-256 key hashing:** Inbound API keys (`scab_...`) are displayed once on creation and persisted only as a SHA-256 hash + short prefix, verified in constant time (`CryptographicOperations.FixedTimeEquals`).
  * **Expiry, revocation & rate limiting:** Keys support optional expiration dates, immediate administrator revocation, and IP rate limiting (`60 req/min`, HTTP `429`), allowing CI/CD pipelines and segmented OT/network tools to register changes without granting SlimCAB outbound network access.
* **No sample data in production:** Never pass `--seed-sample-data` or `Seed__SampleData=true` on production instances.

---

## 4. Backup, Restore & Retention

### 4.1 Consistent Backups
* **SQLite (with WAL mode active):** Never copy the `.db` file using `cp` while running. Use SQLite's online backup command:
  ```bash
  sqlite3 /data/slimcab.db ".backup '/backups/slimcab-$(date +%F).db'"
  ```
* **PostgreSQL:**
  ```bash
  pg_dump -Fc -h db -U slimcab slimcab > /backups/slimcab-$(date +%F).dump
  ```
* Also back up `/data/keys` (ASP.NET Core Data Protection keys) alongside the database — in high-security deployments, mount `/data/keys` on a separate volume from the database and enable X.509 certificate wrapping (`Security__DataProtectionCertificatePath`).

### 4.2 Retention, GDPR Anonymization & Data Protection
* `AuditEvent` records store `ActorDisplayName` and `ActorTeamName` as immutable point-in-time snapshots for audit traceability (`ISA 5.2.6`).
* Configure `Security__AuthAuditRetentionDays` to automatically purge expired authentication/session events while preserving change-management and approval audit trails.
* Departed users can be permanently anonymized under GDPR Art. 17 under **Settings -> Users & Roles**; see [11-gdpr-privacy-and-compliance.md](11-gdpr-privacy-and-compliance.md) for the complete data inventory, TOMs, and Works Council notes.
