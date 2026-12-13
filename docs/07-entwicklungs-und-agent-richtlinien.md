# Entwicklungs- und AI-Agent-Richtlinien

> **Zweck:** Dieses Dokument definiert verbindliche Regeln für menschliche Entwickler und KI-Coding-Agents bei der Code-Erzeugung in `SlimCAB`. Jede Pull-Request-Prüfung und jeder Agent-Prompt sollte auf diese Regeln verweisen.

---

## 1. Sprach- und Terminologie-Regeln

1. **Code & Kommentare strikt auf Englisch:**
   * Alle Klassennamen, Methoden, Properties, Variablen, Enums, DB-Tabellen/Spalten, Migrationsnamen, XML-Docstrings, Inline-Kommentare, Log-Meldungen, Unit-Tests und Git-Commit-Messages müssen **englisch** sein.
2. **Benutzeroberfläche (UI) ausschließlich auf Englisch:**
   * Sämtliche UI-Texte, Labels, Validierungsfehler, Tooltips, Badges, PDF-Berichte und CSV-Spaltenheader sind **englisch**. Keine deutschen UI-Strings und keine gemischtsprachigen Menüs.
3. **Wording-Disziplin:**
   * Klare, knappe Sprache für nicht-technische Benutzer (`TeamMember`, `Viewer`, `Moderator`, QM).
   * **Keine Emojis** im UI-Markup, in Strings, in Icons oder in Logs.
   * **Keine KI-typischen Floskeln** (kein *"Awesome!"*, *"Let's dive in"*, *"Seamlessly"*, *"Empower"*).
   * **Keine herstellerspezifischen Produktnamen** im Code oder in der UI (kein hardcoded *"Jira"*, *"GitLab"*, *"Keycloak"*, *"Entra ID"* – stattdessen `Reference Link` bzw. `Identity Provider / OIDC`).

---

## 2. .NET 10 & Blazor InteractiveServer Vorgaben

1. **Moderne C#-Standards:**
   * `<Nullable>enable</Nullable>` und `<ImplicitUsings>enable</ImplicitUsings>` in allen `.csproj`-Dateien; Compiler-Warnings zu Nullability werden nicht unterdrückt.
   * File-scoped Namespaces (`namespace SlimCAB.Domain.Services;`).
   * Unveränderliche `record`-Typen für DTOs und Ergebnisobjekte bevorzugen.
   * `CancellationToken` konsequent durch alle `async`-Methoden vom UI-/Endpoint-Layer bis EF Core durchreichen.
2. **Blazor InteractiveServer Sicherheit & Stabilität:**
   * **Immer `IDbContextFactory<AppDbContext>` nutzen** (`await using var db = await _dbFactory.CreateDbContextAsync(ct);`). Niemals einen Scoped-`DbContext` in Blazor-Komponenten oder langlebigen Services halten.
   * **Keine Datenzugriffslogik in `.razor`-Dateien:** `.razor`-Dateien kümmern sich ausschließlich um UI-State, Darstellung und Aufrufe von Application-Services.
   * Code-Behind (`.razor.cs`) verwenden, sobald eine Komponente mehr als ~50 Zeilen C#-Logik enthält.
   * Bei Live-Events (`MeetingSyncService` -> `StateHasChanged`) immer `InvokeAsync(StateHasChanged)` verwenden und Events in `IDisposable.Dispose()` / `IAsyncDisposable` sauber deregistrieren, um Memory-Leaks in Circuits zu vermeiden.

---

## 3. UI-Implementierungsregeln (MudBlazor)

1. **Ausschließlich MudBlazor-Komponenten & Theme-Tokens:**
   * Keine selbstgebauten CSS-Grids, Modals oder Buttons, wenn MudBlazor (`MudDataGrid`/`MudTable`, `MudDialog`, `MudDrawer`, `MudAutocomplete`, `MudChip`, `MudAlert`) eine Standardkomponente bietet.
   * Keine hartkodierten Hex-Farben in `.razor`-Komponenten – immer die zentral definierten `SlimCabTheme`-Farbrollen (`Color.Primary`, `Color.Warning`, `Color.Error`, `Color.Success`) oder CSS-Variablen (`--mud-palette-*`) nutzen.
2. **Ausschließlich Google Material Icons:**
   * Icons nur über `Icons.Material.Outlined.*` (oder `Filled.*` für aktive States) einbinden. Niemals Inline-`<svg>`-Dateien für UI-Icons generieren oder externe Icon-Pakete nachziehen.

---

## 4. Architektur- & Code-Qualität (DRY, KISS, SOLID)

### 4.1 DRY (Don't Repeat Yourself)
* **UI-Bausteine wiederverwenden:** Status-Badges, Risiko-Indikatoren, Referenz-Link-Listen, System-Picker und Kollisions-Banner werden genau einmal unter `SlimCAB.Web/Components/Shared/` gebaut und überall (Team-Ansicht, CAB-Spotlight, Incident Lookup) wiederverwendet.
* **Zentrale Regeln statt verstreuter `if`-Abfragen:** Die Logik, wann erweiterte Felder benötigt werden oder ob ein Zeitfenster kollidiert, liegt an einer einzigen Stelle in `SlimCAB.Domain/Services/` – UI-Validierung und Server-Validierung rufen exakt dieselbe Domänenmethode auf.

### 4.2 KISS (Keep It Simple, Stupid)
* **Keine Over-Engineering-Schichten:** Kein generisches `IRepository<T>` / `IUnitOfWork` über EF Core stülpen – `AppDbContext` ist bereits Repository + Unit of Work. Application-Services arbeiten direkt mit `IDbContextFactory<AppDbContext>` bzw. schlanken Query-/Command-Services.
* **Keine unnötigen MediatR-/CQRS-Frameworks:** Explizite, klar benannte Application-Services (`ChangeCommandService`, `IncidentLookupService`) sind direkter lesbar, einfacher zu debuggen und leichter für Open-Source-Contributoren.
* **Zero-Integration einhalten:** Niemals ausgehende `HttpClient`-Aufrufe an externe Systeme hinzufügen.

### 4.3 SOLID
* **Single Responsibility:** Trennung zwischen Domänenregeln (`SlimCAB.Domain`), Orchestrierung/Persistenz (`SlimCAB.Application` / `SlimCAB.Infrastructure`) und Darstellung (`SlimCAB.Web`).
* **Dependency Inversion:** `SlimCAB.Application` definiert schlanke Ports (`IAuditWriter`, `ICsvExporter`, `IIcsFeedGenerator`, `IMeetingSyncService`, `IDateTimeProvider`), die in `SlimCAB.Infrastructure` implementiert werden. So bleiben Domänen- und Anwendungslogik ohne echte Datenbank oder Browser testbar.
* **Open/Closed bei Providern & Exporten:** Neue Exportformate oder Authentifizierungsoptionen lassen sich über bestehende Interfaces ergänzen, ohne bestehende Use-Case-Services umzubauen.

---

## 5. Pragmatische Unit-Test-Richtlinie

**Grundsatz:** Unit-Tests müssen **Verhalten und Geschäftsregeln absichern**, nicht Implementierungsdetails oder triviale Zuweisungen verdoppeln. Zu viele feingranulare Tests bremsen Refactorings aus und erzeugen ständige Anpassungskosten.

### Was GETESTET werden MUSS (Hoher Nutzen, hohe Stabilität)
1. **Domänenlogik in `SlimCAB.Domain`:**
   * `ChangeStateMachine`: erlaubte und verbotene Statusübergänge, Pflichtfeld-Regeln für `High`-Risiko / `MaintenanceWindow` / `HardFreeze`-Ausnahmen.
   * `ConflictDetector`: zeitliche Überlappungslogik (Randfälle: direkt angrenzende Fenster `10:00–11:00` vs. `11:00–12:00` sind *keine* Kollision), System- vs. Abhängigkeitskonflikte, `SoftWarning` vs. `HardFreeze`.
   * `DependencyGraphResolver`: 1-Hop- und 2-Hop-Auflösung inklusive Zyklenschutz (`A -> B -> A` darf nicht endlos laufen).
   * `UrlPatternMatcher`: Präfix- und Regex-Treffer, Prioritätsreihenfolge, sicheres Verhalten bei ungültigen Mustern.
2. **Berechnungen & Exporte:**
   * `GovernanceReportService`: KPI-Berechnungen (Change Failure Rate, Emergency Ratio, Average Lead Time bei Division durch 0 / leeren Zeiträumen).
   * `CsvExporter` & `IcsFeedGenerator`: korrektes Escaping (Kommas, Anführungszeichen, Zeilenumbrüche, UTF-8 BOM, gültige RFC-5545-Zeitstempel).
   * `AuditEvent`: Nachweis, dass zustandsverändernde Commands (`Approve`, `FlagAsIncidentCause`, `FreezeException`) den passenden Audit-Eintrag erzeugen (In-Memory SQLite oder Test-Double).

### Was NICHT mit Unit-Tests überfrachtet werden soll
* Keine Unit-Tests für reine DTO-Properties, Auto-Properties, Enum-Werte oder EF-Core-Standard-CRUD ohne Geschäftslogik.
* Keine fragilen UI-Markup-Snapshot-Tests mit bUnit für MudBlazor-Layouts (UI-Layout wird visuell und über kompakte E2E-/Smoke-Checks geprüft).
* Keine exzessiven Mock-Verifikationen (`Verify(x => x.Method(), Times.Once)` für triviale Weiterleitungen) – lieber Zustand/Ergebnis prüfen statt Aufruf-Reihenfolgen zu verdrahten.

---

## 6. Checkliste vor Abschluss jeder Aufgabe (Agent Self-Check)

- [ ] Sind alle neuen UI-Strings englisch, sachlich, frei von Emojis und frei von KI-Floskeln?
- [ ] Wurden ausschließlich MudBlazor-Komponenten und `Icons.Material.*` verwendet?
- [ ] Nutzt jeder Datenzugriff `IDbContextFactory<AppDbContext>` mit `CancellationToken`?
- [ ] Existieren keine herstellerspezifischen Namen (Ticket-/Git-/OIDC-Anbieter) im Code oder in der UI?
- [ ] Sind neue Geschäftsregeln in `SlimCAB.Domain` platziert und durch fokussierte xUnit-Tests abgesichert?
- [ ] Kompilieren alle Projekte ohne neue Warnings (`dotnet build`) und laufen die relevanten Tests (`dotnet test`)?
