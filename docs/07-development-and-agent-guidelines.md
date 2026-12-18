# Development & AI Agent Guidelines

> **Purpose:** Binding engineering, architecture, UI, and testing rules for human contributors and coding agents working on `SlimCAB`.

---

## 1. Language & Terminology Rules

1. **Code & comments strictly in English:**
   * All class names, methods, properties, variables, enums, database tables/columns, migration names, XML docstrings, inline comments, log messages, unit tests, and commit messages must be written in **English**.
2. **User interface strictly in English:**
   * All UI text, labels, validation messages, tooltips, badges, PDF reports, and CSV headers must be **English**.
3. **Wording discipline:**
   * Clear, concise language suitable for non-technical users (`TeamMember`, `Viewer`, `Moderator`, QM).
   * **Zero emojis** in UI markup, strings, icons, documentation, or logs.
   * **No AI clichés** (no *"Awesome!"*, *"Let's dive in"*, *"Seamlessly"*, *"Empower"*).
   * **Vendor-neutral core workflows:** Core change, CAB, and OIDC UI/code use generic terms (`Reference Link`, `Identity Provider / OIDC`); external provider names (`GitHub`, `GitLab`, `AzureDevOps`, `Bitbucket`, `Jira`, `YouTrack`, `OpenProject`) are scoped strictly to the modular `IExternalChangeSource` integration feature.

---

## 2. .NET 10 & Blazor InteractiveServer Rules

1. **Modern C# standards:**
   * Keep `<Nullable>enable</Nullable>` and `<ImplicitUsings>enable</ImplicitUsings>` in every `.csproj`; do not suppress nullability warnings.
   * Use file-scoped namespaces (`namespace SlimCAB.Domain.Services;`).
   * Prefer immutable `record` types for DTOs and requests.
   * Pass `CancellationToken` through all async layers from web endpoints/UI services down to EF Core.
2. **Blazor InteractiveServer safety & stability:**
   * **Always use `IAppDbContextFactory` / `IDbContextFactory<AppDbContext>`** (`await using var db = await _dbFactory.CreateDbContextAsync(ct);`). Never hold a scoped `DbContext` in Blazor components or long-lived services.
   * **No direct data-access logic in `.razor` files:** Components interact only with application services.
   * Use code-behind (`.razor.cs`) when a component exceeds ~50–60 lines of non-trivial state logic.
   * Dispatch external/event updates (`MeetingSyncService`, `AppStateNotifier`) via `InvokeAsync(..., StateHasChanged)` and unsubscribe in `IDisposable.Dispose()` / `IAsyncDisposable.DisposeAsync()`.

---

## 3. UI Implementation Rules (MudBlazor)

1. **MudBlazor components & theme tokens only:**
   * Prefer standard MudBlazor components (`MudTable`, `MudDialog`, `MudDrawer`, `MudAutocomplete`, `MudChip`, `MudAlert`) over custom HTML/CSS widgets.
   * Reference theme colors (`Color.Primary`, `Color.Warning`, `Color.Error`, `Color.Success`) or `SlimCabTheme` tokens rather than duplicating ad-hoc color logic.
2. **Google Material Icons only:**
   * Use `Icons.Material.Outlined.*` (or `Filled.*` for active states) exclusively. Never generate custom inline SVG icons or add external icon libraries.
3. **Preserve existing comments and docstrings:**
   * Keep unrelated documentation comments intact when modifying files.

---

## 4. Architecture & Code Quality (DRY, KISS, SOLID)

### 4.1 DRY (Don't Repeat Yourself)
* **Reuse shared UI components:** Badges, system pickers, conflict alert lists, reference link editors, and help tips live once in `SlimCAB.Web/Components/Shared/` and are reused across views.
* **Single source of domain rules:** Field requirement checks (`RequiresExtendedDetails`), conflict rules (`ConflictDetector`), and state transitions live in `SlimCAB.Domain/Services/` and are shared by both UI disclosure and server validation.

### 4.2 KISS (Keep It Simple, Stupid)
* **Avoid over-abstraction:** Do not wrap EF Core in generic `IRepository<T>` / `IUnitOfWork` layers — `AppDbContext` already implements those patterns. Application services work directly with `IAppDbContextFactory`.
* **No unnecessary MediatR/CQRS boilerplate:** Explicit feature services (`ChangeCommandService`, `IncidentLookupService`) are easy to trace and maintain.
* **Isolate External Integrations:** SlimCAB runs in zero-integration mode by default. All opt-in outbound API calls must go through `IExternalChangeSource` and `ISafeExternalHttpClientFactory` inside `SlimCAB.Infrastructure/Integrations/`.

### 4.3 SOLID
* **Single Responsibility:** Clear boundaries between `SlimCAB.Domain` (rules), `SlimCAB.Application` (use cases), `SlimCAB.Infrastructure` (EF Core, auth, exports, sync), and `SlimCAB.Web` (UI & HTTP endpoints).
* **Dependency Inversion:** `SlimCAB.Application` defines focused ports (`IAuditWriter`, `ICsvAuditExporter`, `IPdfManagementReportExporter`, `IIcsFeedGenerator`, `IMeetingSyncService`, `IAppDbContextFactory`) implemented in `SlimCAB.Infrastructure`.
* **Open/Closed for exports and providers:** Additional export formats or persistence providers plug in via existing interfaces without modifying domain or UI logic.

---

## 5. Pragmatic Unit Testing Policy

**Guideline:** Unit tests verify **business rules and behavior**, not trivial property assignments or UI snapshots.

### What MUST be tested
1. **Domain logic (`SlimCAB.Domain`):**
   * `ChangeStateMachine`: allowed/disallowed transitions and required field rules (`High` risk, `MaintenanceWindow`, `Critical` systems, `HardFreeze` exceptions).
   * `ConflictDetector`: time overlap boundary checks (adjacent `10:00–11:00` vs. `11:00–12:00` windows are *not* overlaps), dependency conflicts, `SoftWarning` vs. `HardFreeze`.
   * `DependencyGraphResolver`: 1-hop and 2-hop traversal with cycle protection (`A -> B -> A`).
   * `UrlPatternMatcher`: prefix and regex matching, priority ordering, safe handling of invalid regex patterns.
   * `PasswordPolicyValidator`: length and character class enforcement.
2. **Calculations, Auth & Exports:**
   * `GovernanceReportService`: KPI calculations (Change Failure Rate, Emergency Ratio, Average Lead Time, empty ranges).
   * `CsvAuditExporter` & `IcsFeedGenerator`: proper escaping, UTF-8 BOM, valid RFC 5545 output.
   * `PdfManagementReportExporter`: non-empty valid PDF output.
   * `AuditWriter` & `LocalAuthService`: audit creation, lockout, and password change verification via In-Memory SQLite.

### What NOT to over-test
* Do not write unit tests for simple DTO auto-properties, enum values, or boilerplate EF Core mappings.
* Do not add brittle bUnit UI snapshot tests or excessive mock call-order assertions.

---

## 6. Pre-Completion Checklist

- [ ] Are all new UI strings English, factual, emoji-free, and free of AI clichés?
- [ ] Were only MudBlazor components and `Icons.Material.*` used?
- [ ] Does every database access use `IAppDbContextFactory` with `CancellationToken`?
- [ ] Are external provider references isolated cleanly behind `IExternalChangeSource` while core workflows remain vendor-neutral?
- [ ] Are domain rules placed in `SlimCAB.Domain` with focused xUnit coverage?
- [ ] Do `dotnet build SlimCAB.slnx` (0 warnings, 0 errors) and `dotnet test SlimCAB.slnx` pass cleanly?
