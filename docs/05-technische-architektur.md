# Technische Architektur & Systemdesign

> **Ziel-Stack:** `.NET 10` · `ASP.NET Core Blazor Web App (InteractiveServer)` · `MudBlazor` · `Entity Framework Core 10` · `SQLite` (Standard) / `PostgreSQL` (optional) · `Generisches OIDC` + `Local Auth` · `Docker`

---

## 1. Technologie-Stack & Architekturentscheidung

| Schicht / Aspekt | Gewählte Technologie | Begründung |
| :--- | :--- | :--- |
| **Runtime & Web Framework** | `.NET 10`, ASP.NET Core Blazor (`InteractiveServer`) | Einheitlicher C#-Stack ohne separaten JS-Build-Prozess; serverseitige SignalR-Circuits ermöglichen den Live-Mitlese-Modus im CAB-Meeting ohne externen Message Broker (z. B. kein Redis nötig im Single-Container). |
| **UI-Komponenten & Icons** | **MudBlazor** (mit `Icons.Material.Outlined` / `Rounded`) | Ausgereifte, konsistente Dark-Theme-Komponenten (`MudTable`, `MudDrawer`, `MudAutocomplete`, `MudDialog`, `MudChip`) und integrierte Google Material Icons ohne eigene Icon-Generierung. |
| **Datenzugriff (ORM)** | **Entity Framework Core 10** | Typsichere Queries, Migrationen und ein gemeinsames Domänenmodell für SQLite und PostgreSQL. |
| **Datenbank (Standard)** | **SQLite** (`Microsoft.EntityFrameworkCore.Sqlite`) | Zero-Config für kleine Unternehmen: ein einzelner Docker-Container mit gemountetem `/data/slimcab.db`. |
| **Datenbank (Skalierung)** | **PostgreSQL** (`Npgsql.EntityFrameworkCore.PostgreSQL`) | Wahlweise per Konfigurationsschalter (`Database:Provider = PostgreSQL`) für größere Abteilungen mit parallelen Zugriffen und zentraler DB-Sicherung. |
| **Authentifizierung** | Generisches **OpenID Connect (OIDC)** + **Local Cookie Auth** | Reiner Standard-OIDC-Client (`Microsoft.AspNetCore.Authentication.OpenIdConnect`) ohne herstellerspezifische SDKs; alternativ lokaler Login für schnelle Tests und Kleinstbetriebe. |
| **Exporte** | Integrierter CSV-Writer (UTF-8 BOM), `.ics`-Generator (RFC 5545), PDF-Generator (`PdfSharpCore` / `PDFsharp`, MIT-Lizenz) | Alle Exporte laufen lokal im Container ohne ausgehende Netzwerkverbindungen und unter strikt freier MIT-Lizenz. |
| **Testing** | **xUnit** | Schlanke Unit-Tests für Domänenlogik, Regel-Engine, KPI-Berechnung und Exporte. |

---

## 2. Modulare Projektstruktur (DRY, KISS, SOLID)

Die Solution `SlimCAB.sln` ist in vier klar getrennte Produktionsprojekte plus ein Testprojekt gegliedert. Die Abhängigkeiten zeigen strikt nach innen:

```text
SlimCAB.Web  --->  SlimCAB.Application  --->  SlimCAB.Domain
     |                     ^
     v                     |
SlimCAB.Infrastructure ----+
```

### 2.1 Projektübersicht

1. **`SlimCAB.Domain`** *(keine externen NuGet-/Framework-Abhängigkeiten)*
   * `Entities/`: Domänenklassen (`ChangeRequest`, `ManagedSystem`, `SystemDependency`, `UrlMatchRule`, `FreezeWindow`, `CabMeeting`, `AuditEvent`, `Team`, `Site`, `ChangeTemplate`, `AppUser`).
   * `Enums/`: `ChangeCategory`, `ChangeStatus`, `ImpactLevel`, `RiskLevel`, `TestStatus`, `RollbackCapability`, `SystemCriticality`, `FreezeSeverity`, `UserRole`, `AuditEventType`.
   * `Services/` *(reine, zustandslose Domänenlogik)*:
     * `ChangeStateMachine`: Validierung erlaubter Statusübergänge & Pflichtfeld-Regeln (Progressive Disclosure / HardFreeze-Ausnahmen).
     * `ConflictDetector`: Prüfung zeitlicher Überlappungen auf demselben System, abhängigen Systemen und Sperrzeiten.
     * `DependencyGraphResolver`: Traversierung von `SystemDependency` (1–2 Hops, zyklensicher) für Blast-Radius und `Incident Lookup`.
     * `UrlPatternMatcher`: Lokales Regex-/Präfix-Matching für `Reference Links`.

2. **`SlimCAB.Application`** *(referenziert nur `SlimCAB.Domain`)*
   * Feature-orientiert strukturiert (`Features/Changes`, `Features/CabMeeting`, `Features/IncidentLookup`, `Features/Governance`, `Features/Catalog`):
   * Use-Case-Services (z. B. `ChangeCommandService`, `ChangeQueryService`, `CabMeetingService`, `IncidentLookupService`, `GovernanceReportService`).
   * DTOs / Request- & Response-Records.
   * Interfaces für Infrastruktur-Ports (`IAuditWriter`, `ICsvExporter`, `IPdfReportExporter`, `IIcsFeedGenerator`, `IMeetingSyncService`, `IDateTimeProvider`).

3. **`SlimCAB.Infrastructure`** *(referenziert `SlimCAB.Application` & `SlimCAB.Domain`)*
   * `Persistence/`: `AppDbContext`, Entity-Konfigurationen (`IEntityTypeConfiguration<T>`), Provider-Registrierung (SQLite vs. PostgreSQL), Migrations-Unterstützung.
   * `Auth/`: Generische OIDC-Registrierung, Claim-zu-Rollen-Mapping (`GroupToRoleMapping`), lokaler Passwort-Hasher (`PasswordHasher<AppUser>`), `ICurrentUserAccessor`.
   * `Exports/`: Implementierungen für CSV, PDF und `.ics`-Kalenderfeeds.
   * `Realtime/`: `InMemoryMeetingSyncService` für die Synchronisation geöffneter CAB-Meeting-Clients.

4. **`SlimCAB.Web`** *(Blazor Server Host)*
   * `Components/Layout/`: `MainLayout.razor`, Navigationsmenü, Dark-Theme-Definition (`SlimCabTheme.cs`).
   * `Components/Shared/`: Wiederverwendbare UI-Bausteine (`StatusBadge.razor`, `SystemPicker.razor`, `ConflictAlertList.razor`, `ReferenceLinkList.razor`).
   * `Features/`: Seiten und feature-spezifische Dialoge (`Changes/`, `CabMeeting/`, `IncidentLookup/`, `Governance/`, `Catalog/`, `Admin/`).
   * `Endpoints/`: Minimale HTTP-Endpunkte für `/health`, `/feeds/calendar.ics`, `/feeds/changes.json` und `/reports/export/...` (Download-Endpunkte für Dateien).

5. **`SlimCAB.Tests`**
   * xUnit-Tests für `SlimCAB.Domain` und zentrale Services aus `SlimCAB.Application` / `SlimCAB.Infrastructure/Exports`.

---

## 3. Blazor InteractiveServer & EF Core Lebenszyklus

Eine häufige Fehlerquelle in Blazor InteractiveServer sind langlebige Circuits in Verbindung mit `DbContext` (Concurrency-Exceptions oder veraltete Caches). Deshalb gilt verbindlich:

* **Kein direkt injizierter Scoped-`DbContext` in Razor-Komponenten oder Services mit Circuit-Lebensdauer.**
* **Verwendung von `IDbContextFactory<AppDbContext>`:** Jeder Anwendungsservice öffnet für genau eine Operation (`await using var db = await _dbFactory.CreateDbContextAsync(ct);`) einen kurzlebigen Kontext und schließt ihn sofort danach.
* **Keine direkten Datenbankabfragen in `.razor`-Dateien:** Komponenten sprechen ausschließlich mit Application-Services.

---

## 4. Datenbank-Strategie: SQLite & PostgreSQL

### 4.1 Konfiguration (`appsettings.json` / Environment Variables)

```json
{
  "Database": {
    "Provider": "Sqlite",
    "ConnectionString": "Data Source=/data/slimcab.db"
  }
}
```
Alternativ für PostgreSQL:
```json
{
  "Database": {
    "Provider": "PostgreSQL",
    "ConnectionString": "Host=db;Port=5432;Database=slimcab;Username=slimcab;Password=***"
  }
}
```

### 4.2 Kompatibilitätsregeln für dualen Provider-Betrieb
Damit alle Queries und Migrationen identisch unter SQLite und PostgreSQL funktionieren:
1. **Separate Migrations-Assemblies oder Provider-spezifische Migrations-Ordner:**
   * `SlimCAB.Infrastructure.Migrations.Sqlite` und `SlimCAB.Infrastructure.Migrations.PostgreSql` (oder bedingte Erzeugung), da Datentypen wie `TEXT` vs. `timestamp with time zone` / `uuid` sich in generierten Migrationen unterscheiden.
2. **Konsequente UTC-Speicherung:** Alle Zeitstempel heißen `*Utc` und nutzen `DateTimeOffset` bzw. UTC-`DateTime` konsistent über ValueConverter für SQLite.
3. **Keine Provider-spezifischen SQL-Strings:** Keine Raw-SQL-Abfragen mit SQLite- oder Postgres-Dialekt; ausschließlich Standard-EF-LINQ.
4. **Indizes explizit definieren:** Zusammengesetzte Indizes auf `(PlannedStartUtc, PlannedEndUtc)`, `(ActualCompletedAtUtc)`, `(PrimarySystemId, Status)` und `(ChangeRequestId, OccurredAtUtc)` garantieren < 200 ms Antwortzeit auch in SQLite bei tausenden Changes.
5. **SQLite WAL-Modus:** Beim Start wird für SQLite automatisch `PRAGMA journal_mode=WAL;` und `PRAGMA busy_timeout=5000;` aktiviert, um parallele Lese-/Schreibzugriffe während eines CAB-Meetings sauber zu handhaben.

---

## 5. Domänen- & Datenmodell (`erDiagram`)

```mermaid
erDiagram
    Team ||--o{ AppUser : "has members"
    Team ||--o{ ManagedSystem : "owns"
    Team ||--o{ ChangeRequest : "submits"
    Site ||--o{ ManagedSystem : "hosts"
    ManagedSystem ||--o{ UrlMatchRule : "matches"
    ManagedSystem ||--o{ SystemDependency : "source"
    ManagedSystem ||--o{ SystemDependency : "target"
    ManagedSystem ||--o{ ChangeRequest : "primary system"
    ChangeRequest ||--o{ ChangeAffectedSystem : "also affects"
    ManagedSystem ||--o{ ChangeAffectedSystem : "affected by"
    ChangeRequest ||--o{ ChangeReferenceLink : "links to"
    ChangeRequest ||--o{ AuditEvent : "records"
    CabMeeting ||--o{ CabMeetingItem : "contains"
    ChangeRequest ||--o{ CabMeetingItem : "reviewed in"
    Team ||--o{ ChangeTemplate : "defines"
    ManagedSystem ||--o{ ChangeTemplate : "targets"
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
        uuid PrimarySystemId FK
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
        uuid PrimarySystemId FK
        string DefaultCategory
        string RecurrenceCronOrRule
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
        bool IsActive
    }
```

---

## 6. Generische Authentifizierung & Autorisierung

### 6.1 Unterstützte Betriebsmodi (`Auth:Mode`)
Konfigurierbar über `appsettings.json` bzw. Umgebungsvariablen:
* `Local`: Integrierte Cookie-Authentifizierung mit gesalzenem Passwort-Hash (`ASP.NET Core Identity PasswordHasher`), geeignet für kleine Teams und schnelles Testen ohne externe Infrastruktur.
* `Oidc`: Standardkonformes **OpenID Connect** (`Authorization Code Flow + PKCE`).
* `Hybrid`: OIDC als primärer SSO-Button plus lokaler Notfall-Admin-Zugang (abschaltbar).

### 6.2 Generische OIDC-Konfiguration (ohne Hersteller-Abhängigkeiten)
Im Quellcode und in der Oberfläche wird ausschließlich Standard-OIDC genutzt (`OpenIdConnectOptions`). Es gibt **keine** Sonderlogik für bestimmte Identitätsanbieter – die Kompatibilität mit beliebigen standardkonformen Anbietern wird rein über Konfiguration erreicht:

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
      },
      "TeamClaimType": "department"
    }
  }
}
```

* **Just-in-Time User Provisioning:** Bei der ersten Anmeldung per OIDC wird automatisch ein `AppUser`-Datensatz (anhand `sub` + Issuer) angelegt bzw. aktualisiert, sodass `AuditEvent`-Einträge stets eindeutig und revisionssicher auf einen Benutzer referenzieren.
* **Sicherheit:** Keine ausgehenden Graph-/REST-Abfragen an den IdP nach dem Login; alle benötigten Informationen kommen aus dem ID-/UserInfo-Token.

---

## 7. Self-Hosting & Deployment (Zero-Integration Container)

* **Multi-Stage Dockerfile:** Basiert auf `mcr.microsoft.com/dotnet/sdk:10.0` (Build) und `mcr.microsoft.com/dotnet/aspnet:10.0` (Runtime, Non-Root-User).
* **Zero-Outbound Guarantee:** Der Container benötigt keinerlei ausgehende Internet- oder Intranet-Verbindungen (ausgenommen Browser-Redirects beim optionalen OIDC-Login bzw. Backend-Token-Exchange mit dem konfigurierten OIDC-`Authority`-Endpunkt). Alle Assets (MudBlazor CSS/JS, Schriften, Material Icons) werden **lokal mit ausgeliefert** (kein CDN-Zwang für Air-Gapped-Netze).
* **Health Check:** `/health` prüft Erreichbarkeit des Webservers und erfolgreiche DB-Verbindung (`SELECT 1`).
* **Deployment-Varianten in `docker-compose.yml`:**
  1. **Minimal (SQLite):** 1 Container + 1 Volume (`/data`).
  2. **Enterprise (PostgreSQL):** App-Container + `postgres:17-alpine` Container + Volume.
