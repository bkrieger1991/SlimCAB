# Umsetzungsplan & Phasen-Roadmap

> **Ziel:** Inkrementelle Umsetzung von SlimCAB in 6 klar abgegrenzten Phasen, sodass bereits früh eine nutzbare Alternative zur Excel-Liste entsteht und danach Schritt für Schritt Moderations-, Fail-Case- und QM-Funktionen ergänzt werden.

---

## Übersicht der Umsetzungsphasen

```mermaid
flowchart LR
    P1["Phase 1: Foundation & Auth"] --> P2["Phase 2: System Catalog & Freezes"]
    P2 --> P3["Phase 3: Dev Quick-Add & Drafts"]
    P3 --> P4["Phase 4: CAB Spotlight Meeting"]
    P4 --> P5["Phase 5: Fail-Case Incident Lookup"]
    P5 --> P6["Phase 6: QM Reports, Feeds & Series"]
```

---

## Phase 1: Foundation, Solution-Setup, Auth & Datenbank-Basis
**Ziel:** Lauffähiges Grundgerüst im Container mit dunkler MudBlazor-Shell, Authentifizierung und umschaltbarer DB (SQLite / PostgreSQL).

* **Arbeitspakete:**
  * Solution-Struktur anlegen (`SlimCAB.Domain`, `SlimCAB.Application`, `SlimCAB.Infrastructure`, `SlimCAB.Web`, `SlimCAB.Tests`).
  * `AppDbContext` + `IDbContextFactory<AppDbContext>` einrichten, Provider-Schalter `Sqlite` (mit WAL-Mode) und `PostgreSQL` samt erster Migration.
  * Generische OIDC-Authentifizierung + Local Auth (`Auth:Mode = Local | Oidc | Hybrid`), Just-in-Time `AppUser`-Provisioning, Rollen (`Viewer`, `TeamMember`, `Moderator`, `Admin`).
  * MudBlazor Dark Theme (`SlimCabTheme`), Layout (`MainLayout`), Sidebar-Navigation, `/health`-Endpunkt, `Dockerfile` und `docker-compose.yml`.
* **Akzeptanzkriterien:**
  * App startet per `docker compose up` mit SQLite out-of-the-box sowie wahlweise mit PostgreSQL.
  * Login funktioniert sowohl lokal als auch gegen einen beliebigen Standard-OIDC-Provider.

---

## Phase 2: Stammdaten, Systemkatalog ("Mini-CMDB") & Sperrzeiten
**Ziel:** Pflege aller Grundlagen, damit Teams ihre Systeme, Abhängigkeiten, URL-Muster und Sperrzeiten hinterlegen können.

* **Arbeitspakete:**
  * CRUD für `Team`, `Site`, `ManagedSystem` (inkl. `OwnerTeam`, `Criticality`, `Sites`).
  * Verwaltung von `SystemDependency` (gerichtete Beziehungen + Zyklusprüfung in `DependencyGraphResolver` inkl. Unit-Tests).
  * Verwaltung von `UrlMatchRule` + lokale Matching-Logik (`UrlPatternMatcher` inkl. Unit-Tests).
  * Verwaltung von `FreezeWindow` (`SoftWarning` vs. `HardFreeze`, Global / Site / System).
* **Akzeptanzkriterien:**
  * Admin kann Systeme, Abhängigkeiten, URL-Regeln und Sperrzeiten über eine saubere MudBlazor-UI pflegen.
  * URL-Muster-Tests und Abhängigkeits-Tests laufen grün.

---

## Phase 3: Perspektive Dev-Teams (Schnelleingabe, Entwürfe & Kollisionsprüfung)
**Ziel:** Vollwertige, schnelle Change-Erfassung, die Excel im Alltag sofort ablöst.

* **Arbeitspakete:**
  * `ChangeRequest`-Entität, `ChangeStateMachine` und append-only `AuditWriter`.
  * `Quick Add` Drawer/Dialog (Shortcut `N`), vorbelegtes Team, angepinnte Team-Systeme, Zeitfenster-Chips.
  * Progressive Disclosure für Risiko-, Test-, Downtime- und Rollback-Felder.
  * Generische `Reference Links` mit lokalem Auto-Vorschlag für `PrimarySystem` per `UrlPatternMatcher`.
  * Live-Kollisions- & Sperrzeit-Erkennung (`ConflictDetector`) im Formular.
  * `Team Drafts` (Entwürfe ohne Datum) + 1-Klick-Übernahme in ein Zeitfenster + 1-Klick `Duplicate`.
  * Top-Banner `Pending Feedback` für abgelaufene Team-Changes (`Completed`, `Rolled Back`, `Reschedule`).
* **Akzeptanzkriterien:**
  * Ein Routine-Change lässt sich in < 30 Sekunden mit eingefügtem Link anlegen.
  * Jede Statusänderung und Freeze-Ausnahme schreibt ein unveränderliches `AuditEvent`.

---

## Phase 4: Perspektive CAB-Moderator (Spotlight-Modus & Live-Protokoll)
**Ziel:** Effizientes Durchführen des wöchentlichen CAB-Meetings im Screenshare und im parallelen Mitlese-Modus.

* **Arbeitspakete:**
  * `CabMeeting` & `CabMeetingItem` Persistenz + `Smart Agenda` Sortierung (Pending Outcomes -> Emergency -> Risk-prioritized Normal / Team Batching -> Standard `For Information Only`).
  * `Spotlight Mode` UI mit vergrößerter Typografie, `Up Next`-Vorschau, Tastatursteuerung (`J`/`K`/`A`/`C`/`D`/`F`/`Space`) und Timebox-Balken.
  * Live-Panel `Context & Conflicts` (gleichzeitige Changes, Nachbarsysteme, aktive Sperrzeiten).
  * 1-Klick Parking Lot (`NeedsClarification` mit beteiligten Teams), Quick-Condition-Chips und `Approve All Remaining` für Standard-Changes.
  * `Team Attendance`-Leiste inkl. `Confirmed: No Changes`.
  * `InMemoryMeetingSyncService` für Live-Follow-Modus und `Discussion Requested`-Flags in Echtzeit.
  * `Close Meeting` mit Snapshot-Protokoll und `Copy Summary (Markdown / Plain Text)`.
* **Akzeptanzkriterien:**
  * Ein komplettes Test-Meeting lässt sich ausschließlich per Tastatur moderieren und als Protokoll abschließen.
  * Zweites geöffnetes Browserfenster synchronisiert Fokuswechsel und `Discussion Requested`-Flags verzögerungsfrei.

---

## Phase 5: Perspektive Fail-Case (`Incident Lookup`)
**Ziel:** Sekundenschnelle Rückwärtssuche bei Störungen im Produktivbetrieb.

* **Arbeitspakete:**
  * Top-Level-Ansicht `Incident Lookup` (Shortcut `/`) mit Zeitfenster-Presets (`24h`, `72h` Default, `7d`, `Custom`).
  * Trennung in `Direct Changes` und `Related System Changes` (1–2 Hops über `DependencyGraphResolver`).
  * Filter nach `Site`, `Status`, `Emergency` + Instant-Suche über Titel, Beschreibung, Rollback-Notizen und Links.
  * 1-Klick `Flag as Incident Cause` mit Audit-Log-Eintrag, Auswirkung auf CFR und automatischer Aufnahme ins nächste CAB-Meeting.
* **Akzeptanzkriterien:**
  * Suche über 72h inkl. 2-Hop-Abhängigkeiten liefert getrennte Ergebnisse in < 200 ms.
  * Als Incident-Ursache markierte Changes erscheinen automatisch im Abschnitt `Emergency & Incident Reviews` des nächsten Meetings.

---

## Phase 6: Perspektive QM-Reporting, Exporte & Wiederkehrende Serien
**Ziel:** Management-Reporting nach oben, Audit-Exporte, Kalender-Feeds und Serien-Vorlagen.

* **Arbeitspakete:**
  * `Reports & Audit` Dashboard mit Zeitraum-, Standort-, System- und Team-Filtern (Total Changes, Change Failure Rate, Emergency Ratio, Freeze Exceptions, Feedback Rate, Average Lead Time).
  * `Export CSV` (UTF-8 BOM, vollständige Audit-Spalten), `Export PDF Report` (Management-Briefing), Einzel-Change `Export Audit Log`.
  * Passive `.ics`-Kalender-Feeds (All, Downtimes, Team, System/Site) und optionaler Read-Only-JSON-Feed.
  * `ChangeTemplate` für wiederkehrende Release-Serien inkl. automatischer Entwurfs-Erzeugung und `Skip This Occurrence`.
* **Akzeptanzkriterien:**
  * PDF-Report und CSV-Export enthalten konsistente Kennzahlen und lassen sich lokal im Container ohne externe Dienste erzeugen.
  * `.ics`-URLs lassen sich direkt in Standard-Kalenderprogrammen abonnieren.

---

## Technische Risiken & Gegenmaßnahmen

| Risiko | Auswirkung | Gegenmaßnahme |
| :--- | :--- | :--- |
| **Langlebige Blazor-Circuits halten `DbContext`** | `InvalidOperationException` bei parallelen Zugriffen, veraltete Daten | Striktes Verbot von Scoped-`DbContext`; ausschließlich `IDbContextFactory<AppDbContext>` pro Operation. |
| **SQLite vs. PostgreSQL Migrations-Drift** | Migration schlägt auf einem der beiden Provider fehl | Getrennte Migrations-Sets pro Provider + CI-Check, der beide Migrationen und Basistests verifiziert. |
| **SQLite Write-Locks während Live-CAB-Meeting** | Kurze Wartezeiten bei gleichzeitigen Flags/Freigaben | Aktivierung von `WAL`-Mode und `busy_timeout=5000` beim Start; kurze Transaktionen. |
| **Unterschiedliche OIDC-Claim-Formate** | Rollen oder Teamnamen werden beim Login nicht erkannt | Konfigurierbare Claim-Keys (`RoleClaimType`, `NameClaimType`, `GroupToRoleMapping`, `DefaultRole`) ohne feste Provider-Logik. |
