# Technical Architecture & System Design

> **Target Stack:** `.NET 10` · `ASP.NET Core Blazor Web App (InteractiveServer)` · `MudBlazor` · `Entity Framework Core 10` · `SQLite` (default) / `PostgreSQL` (optional) · `Generic OIDC` + `Local Auth` · `Docker`

---

## 1. Technology Stack & Architectural Decisions

| Layer / Concern | Selected Technology | Rationale |
| :--- | :--- | :--- |
| **Runtime & Web Framework** | `.NET 10`, ASP.NET Core Blazor (`InteractiveServer`) | Unified C# stack without a separate JS build pipeline; server-side SignalR circuits enable live CAB meeting participant synchronization without an external message broker (no Redis required for single-container setups). |
| **UI Components & Icons** | **MudBlazor** (`Icons.Material.Outlined` / `Filled`) | Consistent dark-theme components (`MudTable`, `MudDrawer`, `MudAutocomplete`, `MudDialog`, `MudChip`) and built-in Google Material Icons without custom SVGs. |
| **Data Access (ORM)** | **Entity Framework Core 10** | Strongly typed LINQ queries, provider migrations, and a shared domain model across SQLite and PostgreSQL. |
| **Database (Default)** | **SQLite** (`Microsoft.EntityFrameworkCore.Sqlite`) | Minimal setup for smaller teams: single Docker container with a mounted `/data/slimcab.db` volume. |
| **Database (Scale)** | **PostgreSQL** (`Npgsql.EntityFrameworkCore.PostgreSQL`) | Switchable via configuration (`Database:Provider = PostgreSQL`) for higher concurrency and centralized database backups. |
| **Authentication** | Generic **OpenID Connect (OIDC)** + **Local Cookie Auth** | Standard OIDC client (`Microsoft.AspNetCore.Authentication.OpenIdConnect`) without vendor-specific SDKs; optional local login for small deployments or evaluation. |
| **Exports** | Built-in CSV writer (UTF-8 BOM), `.ics` generator (RFC 5545), PDF generator (`PDFsharp`, MIT License) | All exports run locally inside the container with no outbound network calls and strictly MIT-compatible dependencies. |
| **Testing** | **xUnit** | Focused unit tests for domain rules, state transitions, KPI metrics, security policies, and exports. |

---

## 2. Modular Project Layout (DRY, KISS, SOLID)

The solution `SlimCAB.slnx` is divided into four production projects and one test project, with dependencies pointing strictly inward:

```text
SlimCAB.Web  --->  SlimCAB.Application  --->  SlimCAB.Domain
     |                     ^
     v                     |
SlimCAB.Infrastructure ----+
```

### 2.1 Project Responsibilities

1. **`SlimCAB.Domain`** *(no external NuGet or framework dependencies)*
   * `Entities/`: Domain entities (`ChangeRequest`, `ManagedSystem`, `SystemDependency`, `UrlMatchRule`, `FreezeWindow`, `CabMeeting`, `AuditEvent`, `Team`, `Site`, `ChangeTemplate`, `AppUser`, `ExternalIntegration`, `InboundApiKey`).
   * `Enums/`: `ChangeCategory`, `ChangeStatus`, `ImpactLevel`, `RiskLevel`, `TestStatus`, `RollbackCapability`, `SystemCriticality`, `FreezeSeverity`, `UserRole`, `AuditEventType`, `DependencyType`, `RecurrencePattern`, `ExternalProviderType`, `ExternalAuthMode`, `IntegrationImportMode`, `IntegrationSyncOutcome`.
   * `Services/` *(pure, stateless domain logic)*:
     * `ChangeStateMachine`: Validates state transitions and progressive disclosure / `HardFreeze` field rules (including unassigned imported drafts).
     * `ConflictDetector`: Detects overlapping changes on affected systems, dependency conflicts, and freeze windows.
     * `DependencyGraphResolver`: Traverses `SystemDependency` edges (1–2 hops, cycle-safe) for conflict checks and `Incident Lookup`.
     * `UrlPatternMatcher`: Local prefix and regex matching for `Reference Links`.
     * `ExternalMarkerMatcher`: Evaluates configurable label, title, and body markers, extracts optional short-code hints (`[CAB:ERP]`), strips marker tags, and converts Jira ADF JSON / Markdown descriptions into clean text.
     * `CabAgendaBuilder`: Builds the 4-section CAB meeting agenda.
     * `PasswordPolicyValidator`: Enforces local password complexity rules.

2. **`SlimCAB.Application`** *(references only `SlimCAB.Domain`)*
   * Feature-grouped (`Features/Changes`, `Features/CabMeeting`, `Features/IncidentLookup`, `Features/Governance`, `Features/Catalog`, `Features/Admin`, `Features/Integrations`).
   * Use-case services (`ChangeCommandService`, `ChangeQueryService`, `ChangeTemplateService`, `CabMeetingService`, `IncidentLookupService`, `GovernanceReportService`, `CatalogService`, `FreezeWindowService`, `UserAdminService`, `SecurityAuditQueryService`, `ExternalIntegrationAdminService`, `ExternalIntegrationSyncService`, `InboundIntegrationService`).
   * DTOs / request and response records.
   * Ports/interfaces implemented in infrastructure (`IAppDbContextFactory`, `IAuditWriter`, `ICsvAuditExporter`, `IPdfManagementReportExporter`, `IIcsFeedGenerator`, `IMeetingSyncService`, `ISampleDataSeeder`, `ICurrentUserAccessor`, `IExternalChangeSource`, `ITokenProtector`, `IExternalUrlValidator`).

3. **`SlimCAB.Infrastructure`** *(references `SlimCAB.Application` & `SlimCAB.Domain`)*
   * `Persistence/`: `AppDbContext`, provider-specific contexts (`SqliteAppDbContext`, `PostgreSqlAppDbContext`), `ProviderDbContextFactory`, separate EF Core migrations, `DatabaseInitializer`, `SampleDataSeeder`.
   * `Auth/`: Generic OIDC registration, claim-to-role mapping (`GroupToRoleMapping`), hardened `LocalAuthService` (lockout, `PasswordHasher<AppUser>`, `SecurityStamp` cookie validation), `CurrentUserAccessor`.
   * `Integrations/`: `DataProtectionTokenProtector`, `ExternalUrlValidator`, `SafeExternalHttpClientFactory` (HTTPS + DNS-rebinding SSRF guard), modular read-only `IExternalChangeSource` adapters (`GitHubChangeSource`, `GitLabChangeSource`, `AzureDevOpsChangeSource`, `BitbucketChangeSource`, `JiraChangeSource`, `YouTrackChangeSource`, `OpenProjectChangeSource`), and `ExternalIntegrationPollingHostedService`.
   * `Exports/`: CSV, PDF (`PDFsharp`), and `.ics` feed generators.
   * `Auditing/`: `AuditWriter` (append-only DB persistence + structured `stdout` JSON logs).
   * `Configuration/`: `DockerSecretExtensions` (`*_FILE` configuration provider).
   * `Realtime/`: `InMemoryMeetingSyncService` for live CAB meeting client sync.

4. **`SlimCAB.Web`** *(Blazor Server Host)*
   * `Components/Layout/`: `MainLayout.razor`, `AuthLayout.razor`, `RedirectToLogin.razor`.
   * `Components/Pages/`: `ErrorPage.razor`.
   * `Components/Shared/`: Reusable components (`StatusBadge.razor`, `RiskImpactBadge.razor`, `SystemPicker.razor`, `SystemMultiPicker.razor`, `ConflictAlertList.razor`, `ReferenceLinkEditor.razor`, `HelpTip.razor`).
   * `Components/Theme/`: `SlimCabTheme.cs`.
   * `Features/`: Feature pages and dialogs (`Changes/`, `CabMeeting/`, `IncidentLookup/`, `Governance/`, `Catalog/`, `Admin/`, `Auth/`).
   * `Endpoints/`: Minimal HTTP endpoints (`/health`, `/auth/*`, `/feeds/*`, `/api/reports/*`, `/api/changes/{id}/audit.csv`, `/api/integrations/ingest`).

5. **`SlimCAB.Tests`**
   * xUnit tests covering `SlimCAB.Domain`, reporting, and export services.

---

## 3. Blazor InteractiveServer & EF Core Lifecycle

In Blazor `InteractiveServer`, long-lived SignalR circuits must never share scoped `DbContext` instances across concurrent async operations. Mandatory rules:

* **Never inject `AppDbContext` directly into `.razor` components or circuit-scoped services.**
* **Use `IAppDbContextFactory` / `IDbContextFactory<AppDbContext>`:** Every application service opens a short-lived context per operation (`await using var db = await _dbFactory.CreateDbContextAsync(ct);`) and disposes it immediately.
* **No direct database queries in `.razor` files:** Components communicate exclusively through application services and propagate cross-component UI refreshes via `AppStateNotifier`.

---

## 4. Database Strategy: SQLite & PostgreSQL

### 4.1 Configuration (`appsettings.json` / Environment Variables)

```json
{
  "Database": {
    "Provider": "Sqlite",
    "ConnectionString": "Data Source=data/slimcab.db"
  }
}
```
PostgreSQL example:
```json
{
  "Database": {
    "Provider": "PostgreSQL",
    "ConnectionString": "Host=db;Port=5432;Database=slimcab;Username=slimcab;Password=***"
  }
}
```

### 4.2 Dual-Provider Compatibility Rules
1. **Separate migrations per provider:** `Persistence/Migrations/Sqlite` (`SqliteAppDbContext`) and `Persistence/Migrations/PostgreSql` (`PostgreSqlAppDbContext`), keeping type mappings (`TEXT` vs. `timestamp with time zone` / `uuid`) cleanly separated.
2. **Consistent UTC timestamps:** Timestamp fields end in `*Utc` and normalize to UTC cleanly across both providers.
3. **No provider-specific raw SQL:** All queries use standard EF Core LINQ expressions.
4. **Explicit indexes:** Composite indexes on `(PlannedStartUtc, PlannedEndUtc)`, `(ActualCompletedAtUtc)`, `(Status)`, and `(ChangeRequestId, OccurredAtUtc)` keep lookback queries fast.
5. **SQLite WAL mode:** Automatically enables `PRAGMA journal_mode=WAL;` and `PRAGMA busy_timeout=5000;` on startup to handle concurrent reads and writes cleanly.

---

## 5. Domain & Data Model (`erDiagram`)

```mermaid
erDiagram
    Team ||--o{ AppUser : "has members"
    Team ||--o{ ManagedSystem : "owns"
    Team ||--o{ ChangeRequest : "submits"
    Site ||--o{ ManagedSystem : "hosts"
    ManagedSystem ||--o{ UrlMatchRule : "matches"
    ManagedSystem ||--o{ SystemDependency : "source"
    ManagedSystem ||--o{ SystemDependency : "target"
    ChangeRequest }o--o{ ManagedSystem : "affects (1..N)"
    ChangeRequest ||--o{ ChangeReferenceLink : "links to"
    ChangeRequest ||--o{ AuditEvent : "records"
    CabMeeting ||--o{ CabMeetingItem : "contains"
    ChangeRequest ||--o{ CabMeetingItem : "reviewed in"
    Team ||--o{ ChangeTemplate : "defines"
    ChangeTemplate }o--o{ ManagedSystem : "targets (1..N)"
    FreezeWindow }o--o{ Site : "applies to"
    FreezeWindow }o--o{ ManagedSystem : "locks"

    Team {
        uuid Id PK
        string Name
        string ShortCode
        string ColorHex
        bool IsActive
    }
    Site {
        uuid Id PK
        string Name
        string Code
        bool IsGlobal
        bool IsActive
    }
    ManagedSystem {
        uuid Id PK
        string Name
        string Code
        string Description
        uuid OwnerTeamId FK
        string Criticality
        bool IsActive
    }
    SystemDependency {
        uuid Id PK
        uuid SourceSystemId FK
        uuid TargetSystemId FK
        string DependencyType
        string Notes
    }
    UrlMatchRule {
        uuid Id PK
        uuid ManagedSystemId FK
        string Pattern
        string PatternType
        string LabelTemplate
        int Priority
    }
    ChangeRequest {
        uuid Id PK
        string Title
        string Summary
        uuid SubmittingTeamId FK
        string Category
        string Status
        datetime PlannedStartUtc
        datetime PlannedEndUtc
        datetime ActualCompletedAtUtc
        string ImpactLevel
        int DowntimeMinutes
        string RiskLevel
        string TestStatus
        string RollbackCapability
        string RollbackNotes
        string FreezeExceptionReason
        bool DiscussionRequested
        bool CausedIncident
        string IncidentReferenceUrl
        string IncidentNotes
        uuid CreatedByUserId FK
        datetime CreatedAtUtc
    }
    ChangeReferenceLink {
        uuid Id PK
        uuid ChangeRequestId FK
        string Url
        string Label
    }
    ChangeTemplate {
        uuid Id PK
        string Name
        uuid TeamId FK
        string Category
        string Pattern
        string DefaultSummary
        string DefaultRollbackNotes
        bool IsActive
    }
    CabMeeting {
        uuid Id PK
        datetime ScheduledAtUtc
        datetime StartedAtUtc
        datetime ClosedAtUtc
        string Status
        string Notes
        string SummaryMarkdownSnapshot
    }
    CabMeetingItem {
        uuid Id PK
        uuid CabMeetingId FK
        uuid ChangeRequestId FK
        int SortOrder
        string Decision
        string ConditionsCsv
        string ModeratorNotes
        string ClarificationTeamsCsv
    }
    FreezeWindow {
        uuid Id PK
        string Title
        string Reason
        datetime StartUtc
        datetime EndUtc
        string Severity
        bool AppliesToAllSystems
    }
    AuditEvent {
        uuid Id PK
        uuid ChangeRequestId FK
        string EntityType
        uuid EntityId
        datetime OccurredAtUtc
        uuid ActorUserId
        string ActorDisplayName
        string ActorTeamName
        string EventType
        string Summary
        string DetailsJson
        uuid CabMeetingId
    }
    AppUser {
        uuid Id PK
        string ExternalSubject
        string Username
        string DisplayName
        string Email
        string Role
        uuid TeamId FK
        bool IsLocalAccount
        string PasswordHash
        string SecurityStamp
        bool IsActive
    }
```

---

## 6. Generic Authentication & Authorization

### 6.1 Supported Modes (`Auth:Mode`)
Configured in `appsettings.json` or environment variables:
* `Local`: Cookie authentication with salted password hashes (`PasswordHasher<AppUser>`), complexity policy, rate limiting, and account lockout.
* `Oidc`: Standard **OpenID Connect** (`Authorization Code + PKCE`).
* `Hybrid`: OIDC SSO alongside local accounts (e.g., break-glass admin access).

### 6.2 Generic OIDC Configuration (Vendor-Neutral)
The application uses standard `OpenIdConnectOptions` with no identity-provider-specific code:

```json
{
  "Auth": {
    "Mode": "Oidc",
    "Oidc": {
      "Authority": "https://idp.example.internal/realms/main",
      "ClientId": "slimcab-web",
      "ClientSecret": "",
      "Scopes": ["openid", "profile", "email", "groups"],
      "NameClaimType": "name",
      "EmailClaimType": "email",
      "RoleClaimType": "groups",
      "DefaultRole": "TeamMember",
      "GroupToRoleMapping": {
        "it-cab-admins": "Admin",
        "it-cab-moderators": "Moderator",
        "it-developers": "TeamMember",
        "it-observers": "Viewer"
      }
    }
  }
}
```

* **Just-in-Time user provisioning:** On first OIDC sign-in, an `AppUser` record is created/updated by `sub` + issuer so every `AuditEvent` links consistently to a local user record.
* **Security:** No outbound Graph/REST calls to the IdP after login; claims come exclusively from the ID/UserInfo token.

---

## 7. Self-Hosting & Deployment (Zero-Integration Default + Opt-In External Sources)

* **Multi-stage Dockerfile:** Built with `mcr.microsoft.com/dotnet/sdk:10.0` and run on `mcr.microsoft.com/dotnet/aspnet:10.0` as a non-root user.
* **Zero-outbound default:** Out of the box, the container makes no outbound network requests (all MudBlazor CSS/JS assets, fonts, and Material Icons are bundled locally with no external CDNs). Inbound CI/CD or ticket push automation uses `POST /api/integrations/ingest` with SHA-256-hashed API keys (requiring zero outbound firewall access), while outbound HTTPS polling occurs strictly on an opt-in basis toward administrator-configured `Authority` (OIDC) or read-only `ExternalIntegration` endpoints (`GitHub`, `GitLab`, `Azure DevOps`, `Bitbucket`, `Jira`, `YouTrack`, `OpenProject`) protected by `SafeExternalHttpClientFactory`.
* **Health check:** `/health` verifies HTTP availability and database connectivity.
* **Compose options:**
  1. `docker-compose.yml`: Single container + `/app/data` volume (SQLite).
  2. `docker-compose.postgres.yml`: App container + PostgreSQL container + persistent volumes.
