# SlimCAB

**Lightweight IT Change Management, CAB Meeting & Deployment Coordination App**

SlimCAB is a focused, self-hosted open-source web application built for internal IT departments and software engineering teams that outgrow shared change spreadsheets but do not want a heavy ITSM monolith. It answers one operational question cleanly: *who is changing what across which systems, when, and why — and how do we coordinate it quickly in a CAB meeting and trace it during an incident?*

SlimCAB follows a strict **zero-integration** model: no outbound API calls, no Git/ticket API tokens, no chat bots, and no external CDNs. All references are pasted as generic links, and the entire application runs inside a single container with SQLite out of the box or PostgreSQL for larger teams.

---

## Key Features

### For Software Engineering & Operations Teams
- **Quick-Add under 30 seconds (`N`):** Global shortcut and drawer pre-populated with your team, pinned team systems, and one-click time window presets.
- **Multi-system / microservice support:** Assign 1 to N equal `Affected Systems` to any change without artificial primary/secondary splits.
- **Paste-and-go reference links:** Paste any issue, pull request, or documentation URL. Local prefix/regex rules automatically suggest matching systems and clean labels without outbound API calls.
- **Progressive disclosure:** Routine low-risk changes require only core fields; downtime, rollback plan, test status, and freeze exception fields expand automatically when risk, criticality, impact, or freezes require them.
- **Team drafts & recurring series:** Capture unscheduled drafts mid-sprint, duplicate past changes in one click, or generate upcoming drafts from `Weekly`, `BiWeekly`, and `Monthly` release series (with one-click occurrence skip).
- **Live collision & freeze warnings:** Immediate inline alerts for overlapping changes on the same or dependent systems and active freeze windows.
- **Pull-based feedback banner:** Overdue team changes appear at the top of the workspace with one-click `Completed`, `Rolled Back`, and `Reschedule` actions.

### For CAB Meeting Moderators
- **Spotlight Mode:** Screenshare- and projector-friendly single-change view with scaled typography, Google Material Icon classification badges, and an `Up Next` preview.
- **Keyboard-first moderation:** Navigate and decide without hunting buttons (`J`/`ArrowRight` Next, `K`/`ArrowLeft` Previous, `A` Approve, `C` Park for Clarification, `D` Defer, `F` Toggle Discussion Flag, `Space` Pause/Resume Timer).
- **Smart 4-section agenda:** Automatically orders `Pending Outcomes`, `Emergency & Incident Reviews`, `Scheduled Changes` (toggleable to `Team Batching`), and `For Information Only` (`Standard` changes with one-click `Approve All Remaining` unless flagged).
- **Live conflict & dependency context:** Side panel showing overlapping windows, upstream/downstream related systems, and active freeze windows for the focused item.
- **Bilateral parking lot & timeboxing:** Park contentious items as `Needs Clarification` across selected teams in one click, track team attendance (`Confirmed: No Changes`), and monitor a subtle per-item timebox bar.
- **Live Follow Mode & instant minutes:** Participants follow the moderator in real time over Blazor InteractiveServer and can raise `Discussion Requested` live. Closing a meeting generates a permanent snapshot with one-click Markdown and plain-text copy.

### For Production Incident Response (`Incident Lookup`)
- **Direct `/` shortcut:** Opens a fixed-filter lookback view (`Last 24 Hours`, `Last 72 Hours`, `Last 7 Days`, `Custom Range`).
- **1–2 hop blast-radius search:** Clearly separates `Direct Changes` on the affected system from `Related System Changes` across upstream/downstream catalog dependencies.
- **One-click incident attribution:** Flag any change as an incident cause (with optional incident reference URL and notes), recording an immutable audit event, updating KPIs, and surfacing it at the next CAB meeting.

### For Quality Management, Governance & TISAX Readiness
- **Immutable audit trail:** Append-only `AuditEvent` history per change, plus security, admin, and export audit logging with structured `stdout` output for SIEM ingestion.
- **System catalog (Mini-CMDB) & freeze windows:** Track system owners, criticality levels, sites, directed dependencies, and `SoftWarning` / `HardFreeze` windows with mandatory exception justifications.
- **Upward management reporting:** Filterable executive KPI dashboard (`Total Changes`, `Change Failure Rate`, `Emergency Ratio`, `Freeze Exceptions`, `Feedback Completion`, `Average Lead Time`, `Closed CAB Meetings`) with UTF-8 BOM CSV export and MIT-licensed PDF management briefing export.
- **Hardened authentication & passive feeds:** Generic OpenID Connect (OIDC) SSO and hardened local auth (complexity policy, rate-limiting, account lockout, `SecurityStamp` session invalidation, optional four-eyes approval enforcement, Docker `*_FILE` secrets). Passive `.ics` and `.json` feeds are protected by default (`Feeds:AllowAnonymous = false`).

---

## Technology Stack

- **Runtime & UI:** `.NET 10`, ASP.NET Core Blazor Web App (`InteractiveServer`), **MudBlazor 9** (dark theme + Google Material Icons)
- **Persistence:** Entity Framework Core 10 with **SQLite** (WAL mode, default) or **PostgreSQL** (`Npgsql.EntityFrameworkCore.PostgreSQL`)
- **Authentication:** Standard **OpenID Connect** (`Authorization Code + PKCE`) and/or hardened local cookie authentication
- **Exports:** Built-in RFC 4180 CSV (UTF-8 BOM), RFC 5545 `.ics` calendar feeds, and **PDFsharp 6.1.1** (MIT License)

---

## Quick Start

### Option 1: Docker Compose (SQLite, Single Container)

```bash
docker compose up -d --build
```

Open `http://localhost:8080`. On first start without an explicit admin password, SlimCAB generates a one-time bootstrap password in the container logs (`docker compose logs slimcab`) and requires a password change upon first sign-in.

### Option 2: Docker Compose (PostgreSQL)

```bash
docker compose -f docker-compose.postgres.yml up -d --build
```

Change the database password in [docker-compose.postgres.yml](docker-compose.postgres.yml) or supply secrets via `*_FILE` environment variables before deploying in production.

### Option 3: Local Development (.NET 10 SDK)

Requires the `.NET 10 SDK` (pinned in [global.json](global.json)).

```bash
dotnet run --project src/SlimCAB.Web/SlimCAB.Web.csproj
```

To populate a realistic 30-day evaluation dataset (teams, systems, dependencies, incidents, past CAB meetings, and recurring series) automatically on startup:

```bash
dotnet run --project src/SlimCAB.Web/SlimCAB.Web.csproj -- --seed-sample-data
```

You can also generate the sample dataset at any time from the UI under **Settings -> Sample Data** (or inspect the startup log for the generated local `admin` password).

---

## Configuration Highlights

All settings can be configured via `src/SlimCAB.Web/appsettings.json` or standard ASP.NET Core environment variables (`__` separator). Sensitive values also support the `*_FILE` suffix for Docker secrets.

| Setting | Default | Description |
| :--- | :--- | :--- |
| `Database__Provider` | `Sqlite` | `Sqlite` or `PostgreSQL` |
| `Database__ConnectionString` | `Data Source=data/slimcab.db` | Connection string (supports `_FILE`) |
| `Auth__Mode` | `Local` | `Local`, `Oidc`, or `Hybrid` |
| `Auth__Oidc__Authority` | `""` | Standard OIDC issuer URL |
| `Auth__Oidc__ClientId` | `""` | OIDC client identifier |
| `Auth__Oidc__ClientSecret` | `""` | OIDC client secret (supports `_FILE`) |
| `Security__SessionTimeoutMinutes` | `60` | Sliding cookie session timeout |
| `Security__RequireSecureCookies` | `false` | Set `true` behind TLS reverse proxy |
| `Security__EnforceFourEyesPrinciple` | `false` | Prevent creators from self-approving non-Standard changes |
| `Feeds__AllowAnonymous` | `false` | Keep `false` in production; use `Feeds__ReadOnlyToken` (supports `_FILE`) |

---

## Security & Compliance

- **Vulnerability reporting:** See [SECURITY.md](SECURITY.md).
- **TISAX (VDA ISA 6.0) & Self-Hosting Hardening Guide:** See [docs/09-tisax-compliance-und-hardening.md](docs/09-tisax-compliance-und-hardening.md) for control mappings, reverse proxy TLS configuration, Docker secrets, and backup procedures.

---

## Documentation

Detailed architecture, role-based specifications, UI/UX standards, and coding guidelines are maintained in [docs/README.md](docs/README.md).

---

## Contributing

Contributions are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) and [docs/07-entwicklungs-und-agent-richtlinien.md](docs/07-entwicklungs-und-agent-richtlinien.md) before opening a pull request.

```bash
dotnet test SlimCAB.slnx
```

---

## License

SlimCAB is free and open-source software licensed under the **MIT License**. See [LICENSE](LICENSE) for details.
