# SlimCAB

**Self-hosted IT change tracking, CAB meeting coordination, and incident change-lookup web application.**

[![CI, Docker & Security Scan](https://github.com/bkrieger1991/SlimCAB/actions/workflows/ci-docker.yml/badge.svg)](https://github.com/bkrieger1991/SlimCAB/actions/workflows/ci-docker.yml)
[![Dependabot Updates](https://github.com/bkrieger1991/SlimCAB/actions/workflows/dependabot/dependabot-updates/badge.svg)](https://github.com/bkrieger1991/SlimCAB/actions/workflows/dependabot/dependabot-updates)
[![Container Image (GHCR)](https://img.shields.io/badge/GHCR-ghcr.io%2Fbkrieger1991%2Fslimcab-2496ED?logo=docker&logoColor=white)](https://ghcr.io/bkrieger1991/slimcab)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/)
[![Blazor InteractiveServer](https://img.shields.io/badge/Blazor-InteractiveServer-512BD4)](https://learn.microsoft.com/aspnet/core/blazor/)
[![Database](https://img.shields.io/badge/Database-SQLite%20%7C%20PostgreSQL-003B57)](#technology-stack)
[![Authentication](https://img.shields.io/badge/Auth-OIDC%20%7C%20Local-1F2937)](#authentication--security)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

SlimCAB is an open-source web application for internal IT departments and software engineering teams that track system changes, review them in Change Advisory Board (CAB) meetings, and search recent changes during production incidents.

It records who changes which systems, in which time window, and for what reason. External issue trackers, repositories, or documents can be referenced as plain URLs with **zero outbound API calls by default**; organizations that want automation can optionally enable read-only outbound change discovery sources (GitHub, GitLab, Azure DevOps, Jira, Bitbucket, YouTrack, OpenProject) or push changes via the hashed-API-key inbound endpoint (`POST /api/integrations/ingest`). It runs in a single container backed by SQLite or PostgreSQL.

**Prebuilt container image (GHCR):**

```bash
docker pull ghcr.io/bkrieger1991/slimcab:latest
```

See [Quick Start](#quick-start) for Docker Compose and local setup instructions.

![SlimCAB Overview](docs/images/overview.png)
<!-- Replace docs/images/overview.png with a main application screenshot -->

---

## Features

### Change Tracking & Scheduling
- **Keyboard shortcut (`N`) & quick-add dialog:** Pre-populates the user's team and provides one-click maintenance window presets.
- **Multi-system assignment:** Assign 1 to N affected systems to any change without distinguishing between primary and secondary systems.
- **URL reference matching:** Paste links to external tickets, pull requests, or runbooks; configurable local prefix or regex rules suggest affected systems and readable labels without outbound API calls.
- **Conditional form fields:** Routine changes require only core fields. Downtime duration, test status, rollback capability/plan, stakeholder notification, and freeze exception reason expand automatically when triggered by risk, impact, category, system criticality, or active freeze windows.
- **Drafts, cloning, and recurring series:** Save unscheduled drafts, duplicate existing changes, or generate drafts from `Weekly`, `BiWeekly`, and `Monthly` templates (with single-occurrence skip).
- **Conflict & freeze checks:** Displays inline warnings for overlapping changes on the same or dependent systems and for `SoftWarning` / `HardFreeze` windows.
- **Overdue outcome banner:** Lists team changes whose planned end time has passed with `Completed`, `Rolled Back`, and `Reschedule` actions.

### CAB Meeting Mode
- **Single-item view (Spotlight):** Displays one agenda item at a time with large typography for screen sharing, alongside a conflict/dependency context panel and an `Up Next` preview.
- **Keyboard navigation:** `J` / `ArrowRight` (next), `K` / `ArrowLeft` (previous), `A` (approve), `C` (park for clarification), `D` (defer), `F` (toggle discussion flag), `Space` (pause/resume timer).
- **Ordered 4-section agenda:** Groups items into `Pending Outcomes`, `Emergency & Incident Reviews`, `Scheduled Changes` (optionally grouped by team), and `For Information Only` (`Standard` changes with bulk approval for unflagged items).
- **Clarification parking lot & team checklist:** Park items across multiple teams as `Needs Clarification`, mark 0-change teams as `Confirmed: No Changes`, and track a per-item timebox indicator.
- **Live participant sync & meeting minutes:** Connected participants follow the active item in real time and can toggle `Discussion Requested`. Closing a session saves an immutable summary snapshot with Markdown and plain-text copy actions.

### Incident Lookup
- **Keyboard shortcut (`/`):** Opens a filtered search across recent changes (`Last 24 Hours`, `Last 72 Hours`, `Last 7 Days`, or custom UTC range).
- **Dependency blast-radius search:** Separates `Direct Changes` on the selected system from `Related System Changes` across 1 or 2 hops in the dependency graph.
- **Incident flagging:** Flag any change as an incident cause (with optional incident link and notes), writing an audit entry, updating failure metrics, and queuing the item for the next CAB review.

### System Catalog, Governance & Reporting
- **System catalog:** Maintain systems, owner teams, criticality (`Low` to `Critical`), sites, directed dependencies (`DependsOn`, `IntegratesWith`, `HostedOn`), local URL rules, and freeze windows (`SoftWarning`, `HardFreeze`).
- **Append-only audit log & SIEM JSON output:** Records change lifecycle transitions, approvals, exports, logins, failed attempts, lockouts, admin lock/unlock, password resets, anonymizations, and role updates in `AuditEvents` and as structured JSON logs to `stdout` (with `ClientIp` and `TraceId`) in Production.
- **KPI overview & exports:** Filterable reporting view (`Total Changes`, `Change Failure Rate`, `Emergency Ratio`, `Freeze Exceptions`, `Feedback Completion`, `Average Lead Time`, `Closed CAB Meetings`) with CSV (`UTF-8` BOM) and MIT-licensed PDF exports.
- **Passive feeds:** Pull-based RFC 5545 `.ics` calendar feed and read-only JSON feed (`/feeds/calendar.ics`, `/feeds/changes.json`).

### Authentication & Security
- **Authentication modes:** Standard OpenID Connect (`Authorization Code + PKCE`), local cookie accounts, or `Hybrid` mode.
- **Local account controls:** Password complexity policy (`12+` characters), login rate limiting (`10` attempts/minute per IP), account lockout (`5` failures / `15` minutes), unified login error message (prevents username enumeration), optional `BootstrapSetupToken` for initial `/auth/setup`, absolute session timeout (`480 min` default), session-only cookies by default, admin lock/unlock for both **Local and SSO (OIDC)** accounts, local password reset, forced session revocation, and `SecurityStamp` validation.
- **Optional four-eyes check:** `Security:EnforceFourEyesPrinciple` blocks change creators from approving their own non-Standard changes.
- **Secret files, headers & supply chain:** Supports Docker `*_FILE` secrets, configurable reverse-proxy trust (`TrustedProxies`/`TrustedNetworks`/`TrustAllProxies`), optional X.509 certificate wrapping for Data Protection keys, strict security headers (incl. dynamic OIDC-aware CSP `form-action`), permissive-only OSS dependencies ([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)), and NuGet/Trivy vulnerability gates.

---

## Screenshots

Save screenshots in [docs/images/](docs/images) using the filenames below, or adjust the paths in this section.

| View | Preview |
| :--- | :--- |
| **Quick-Add Change & Conflicts** | ![Quick-Add Change Dialog](docs/images/quick-add.png) |
| **CAB Meeting Preparation** | ![CAB Meeting Preparation](docs/images/cab-meeting-prep.png) |
| **CAB Meeting Spotlight** | ![CAB Meeting Spotlight](docs/images/cab-meeting.png) |
| **Incident Lookup (1–2 Hops)** | ![Incident Lookup](docs/images/incident-lookup.png) |
| **Reports & Audit** | ![Reports and Audit](docs/images/reports.png) |
| **System Catalog & Dependencies** | ![System Catalog](docs/images/catalog.png) |

---

## Roles & Permissions

SlimCAB uses four hierarchical application roles (`Viewer` < `TeamMember` < `Moderator` < `Admin`). Higher roles inherit all permissions of lower roles. `Team` assignments are organizational (used for form defaults, team filters, and CAB attendance) and do not grant permissions.

| Role | Access Scope |
| :--- | :--- |
| `Viewer` | Read-only access to changes, calendar, CAB meeting minutes/follow mode, incident search, system catalog, KPI reports, and CSV/PDF exports. |
| `TeamMember` | All `Viewer` permissions, plus creating/editing/duplicating changes and recurring series, toggling `Discussion Requested`, recording change outcomes (`Completed`, `Rolled Back`, `Reschedule`), and flagging incident causes. |
| `Moderator` | All `TeamMember` permissions, plus starting and closing CAB meetings, navigating Spotlight mode, recording meeting decisions and conditions, approving remaining `Standard` changes, and confirming team `No Changes`. |
| `Admin` | All `Moderator` permissions, plus creating/archiving teams, systems, dependencies, URL match rules, freeze windows, sites, and managing local users, roles, security logs, and sample data (`/settings`). |

When using OIDC (`Auth:Mode` = `Oidc` or `Hybrid`), external group/role claims (`Auth:Oidc:RoleClaimType`) are mapped via `Auth:Oidc:GroupToRoleMapping`. If a user belongs to multiple mapped groups, the highest matching role applies. No role, including `Admin`, can modify or delete `AuditEvents`.

Full permission matrix and OIDC mapping details: [docs/10-roles-and-permissions.md](docs/10-roles-and-permissions.md).

---

## Technology Stack

- **Runtime & UI:** `.NET 10`, ASP.NET Core Blazor (`InteractiveServer`), MudBlazor 9 (dark theme, Google Material Icons)
- **Database:** Entity Framework Core 10 with SQLite (WAL mode, default) or PostgreSQL (`Npgsql.EntityFrameworkCore.PostgreSQL`)
- **Authentication:** OpenID Connect (`Authorization Code + PKCE`) and/or local cookie authentication
- **Exports:** RFC 4180 CSV (`UTF-8` BOM), RFC 5545 `.ics` feeds, PDFsharp `6.1.1` (MIT License)

---

## Quick Start

### Option 1: Docker Compose (SQLite)

```bash
docker compose up -d --build
```

Open `http://localhost:8080`. On first startup (when no active `Admin` exists), SlimCAB enters **Initialize Mode** and directs you to `/auth/setup` to create the initial local administrator account (no hardcoded default password). For internet- or intranet-exposed deployments, set `Security__BootstrapSetupToken` (or `Security__BootstrapSetupToken_FILE`) to gate initial setup.

### Option 2: Docker Compose (PostgreSQL)

```bash
docker compose -f docker-compose.postgres.yml up -d --build
```

Change the database password in [docker-compose.postgres.yml](docker-compose.postgres.yml) or pass credentials via `*_FILE` environment variables before production use.

### Option 3: Local Run (.NET 10 SDK)

Requires `.NET 10 SDK` (pinned in [global.json](global.json)):

```bash
dotnet run --project src/SlimCAB.Web/SlimCAB.Web.csproj
```

To populate a 30-day sample dataset (teams, systems, dependencies, freeze windows, past CAB meetings, recurring series, and changes) on startup:

```bash
dotnet run --project src/SlimCAB.Web/SlimCAB.Web.csproj -- --seed-sample-data
```

Sample data can also be generated from the UI under **Settings -> Sample Data**. Check the startup console output for the generated `admin` password on first run.

---

## Configuration

Settings can be provided in `src/SlimCAB.Web/appsettings.json` or via ASP.NET Core environment variables (`__` separator). Sensitive values also support a `*_FILE` suffix for Docker secrets.

| Setting | Default | Description |
| :--- | :--- | :--- |
| `Database__Provider` | `Sqlite` | `Sqlite` or `PostgreSQL` |
| `Database__ConnectionString` | `Data Source=data/slimcab.db` | Database connection string (supports `_FILE`) |
| `Auth__Mode` | `Local` | `Local`, `Oidc`, or `Hybrid` |
| `Auth__Oidc__Authority` | `""` | Standard OIDC issuer URL |
| `Auth__Oidc__ClientId` | `""` | OIDC client identifier |
| `Auth__Oidc__ClientSecret` | `""` | OIDC client secret (supports `_FILE`) |
| `Auth__Oidc__RoleClaimType` | `groups` | Claim type containing external group/role names |
| `Auth__Oidc__DefaultRole` | `TeamMember` | Fallback role if no group mapping matches |
| `Security__SessionTimeoutMinutes` | `60` | Sliding cookie session timeout |
| `Security__AbsoluteSessionTimeoutMinutes` | `480` | Absolute maximum session lifetime (`0` disables) |
| `Security__PersistentSessions` | `false` | Keep cookie across browser restarts (`false` = session-only) |
| `Security__RequireSecureCookies` | `false` | Set `true` behind a TLS reverse proxy |
| `Security__EnforceFourEyesPrinciple` | `false` | Block creators from self-approving non-Standard changes |
| `Security__BootstrapSetupToken` | `""` | Optional token gating `/auth/setup` (supports `_FILE`) |
| `Security__TrustedProxies__0` / `TrustedNetworks__0` | `[]` | Optional reverse proxy IPs / CIDRs for `X-Forwarded-*` |
| `Security__TrustAllProxies` | `false` | Opt-in wildcard proxy trust for simple Docker/POC proxies |
| `Security__AuthAuditRetentionDays` | `0` | Optional auto-purge age in days for auth/session logs (`0` = keep all) |
| `Security__DataProtectionCertificatePath` | `""` | Optional `.pfx` certificate path to wrap `/data/keys` (password via `_FILE`) |
| `Logging__UseJsonConsole` | Production: `true` | Emit structured JSON logs to `stdout` for SIEM ingestion |
| `ChangeScheduling__DateMode` | `DateTimeRange` | `DateTimeRange` (start/end UTC time) or `DateOnly` (single calendar day) |
| `ChangeScheduling__DateOptional` | `false` | Allow submitting changes for CAB review without a planned date (`TBD`) |
| `Branding__AppTitle` | `SlimCAB` | Custom application title displayed in the top header and login page |
| `Branding__CustomCssPath` | `data/custom.css` | Path to an optional CSS file overriding `--sc-*` variables (`/data/custom.css` in Docker) |
| `Branding__ShowAttribution` | `true` | Show the subtle `SlimCAB by bkrieger1991` GitHub link at the bottom of the sidebar (`false` hides external link) |
| `Feeds__AllowAnonymous` | `false` | Keep `false` in production; use `Feeds__ReadOnlyToken` (supports `_FILE`) |

### Custom Styling

You can override theme colors, backgrounds, and CSS rules without rebuilding the image by mounting a CSS file into `/data/custom.css` (served at `/branding/custom.css` and bridged into MudBlazor's palette variables):

```yaml
services:
  slimcab:
    volumes:
      - slimcab_data:/data
      - ./my-theme.css:/data/custom.css:ro
```

See [docs/custom-theme.example.css](docs/custom-theme.example.css) for the list of supported `--sc-*` variables.

---

## Security & Compliance

- **Vulnerability reporting:** [SECURITY.md](SECURITY.md)
- **Hardening & VDA ISA 6.0 / TISAX guide:** [docs/09-tisax-compliance-and-hardening.md](docs/09-tisax-compliance-and-hardening.md)
- **Roles & permissions specification:** [docs/10-roles-and-permissions.md](docs/10-roles-and-permissions.md)
- **GDPR (DSGVO) & Works Council guide:** [docs/11-gdpr-privacy-and-compliance.md](docs/11-gdpr-privacy-and-compliance.md)
- **Third-party OSS licenses:** [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

---

## Documentation

Architecture, role-specific design notes, UI guidelines, and roadmap documentation are located in [docs/README.md](docs/README.md).

---

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md) and [docs/07-development-and-agent-guidelines.md](docs/07-development-and-agent-guidelines.md) before opening a pull request.

```bash
dotnet test SlimCAB.slnx
```

---

## Supporting SlimCAB

SlimCAB is free and open-source under the MIT License. If it is useful to your team, you can voluntarily support ongoing development via:

[![GitHub Sponsors](https://img.shields.io/badge/GitHub%20Sponsors-bkrieger1991-EA4AAA?logo=githubsponsors&logoColor=white)](https://github.com/sponsors/bkrieger1991)
[![Buy Me a Coffee](https://img.shields.io/badge/Buy%20Me%20a%20Coffee-bennikrieger-FFDD00?logo=buymeacoffee&logoColor=000000)](https://buymeacoffee.com/bennikrieger)

Sponsorships and tips are strictly voluntary contributions to open-source development and do not constitute a commercial support contract or SLA.

---

## License

Licensed under the **MIT License**. See [LICENSE](LICENSE).
