# UI/UX-Konzept, Designsystem & Wording-Richtlinien

> **Kernprinzipien:** Ruhiges, dunkles, professionelles Erscheinungsbild · Strikt englische Oberfläche · Ausschließlich Google Material Icons via MudBlazor · Keine Emojis · Verständliches, nicht-technisches Wording ohne KI-Floskeln.

---

## 1. Visuelles Designsystem (MudBlazor Dark Theme)

Die Anwendung nutzt ein speziell abgestimmtes dunkles Farbschema (`SlimCabTheme`), das sowohl für die tägliche Arbeit der Teams, für Bereitschaftseinsätze bei Nacht als auch für kontrastreiche Beamer-/Screenshare-Übertragungen im CAB-Meeting optimiert ist.

### 1.1 Farbpalette (Design Tokens)

| Token / Rolle | Hex-Wert | Einsatzbereich |
| :--- | :--- | :--- |
| `Background` | `#0F141B` | Haupthintergrund der Anwendung |
| `Surface` | `#161D26` | Karten (`MudCard`), Dialoge, Hauptpanels |
| `SurfaceElevated` | `#1E2733` | Tabellen-Header, Popover, `Up Next`-Karte, Hover-Zustände |
| `DrawerBackground` | `#121820` | Linke Navigationsleiste |
| `AppbarBackground` | `#121820` | Obere Aktionsleiste |
| `LinesDefault` | `#283342` | Dezente Trennlinien & Kartenrahmen (1px) |
| `TextPrimary` | `#E6EDF5` | Haupttext, Überschriften (hoher Kontrast ohne hartes Reinweiß) |
| `TextSecondary` | `#9FB0C3` | Meta-Informationen, Beschriftungen, Zeitstempel |
| `Primary` | `#3B82F6` | Primäre Aktionen (`New Change`, `Approve`, aktive Tabs) |
| `Info` | `#38BDF8` | Hinweise, `Standard`-Kategorie, Synchronisationsstatus |
| `Success` | `#22C55E` | `Approved`, `Completed`, bestätigte Teams |
| `Warning` | `#F59E0B` | `Needs Clarification`, `SoftFreeze`, mittlere Risiken, Timebox > 80 % |
| `Error` | `#EF4444` | `Emergency`, `Rolled Back`, `HardFreeze`, `High` Risk, Incident-Markierung |

### 1.2 Typografie & Lesbarkeit
* **Primärschrift:** `Inter` (lokal gehostet im `wwwroot/fonts/`-Verzeichnis – kein Google-Fonts-CDN-Aufruf).
* **Monospace-Schrift:** `JetBrains Mono` für Zeitfenster, Systemcodes (`ERP-CORE`), IDs und Tastenkürzel-Hinweise (`[N]`, `[A]`).
* **Spotlight-Skalierung:** Im CAB-Spotlight-Modus wird die Basis-Schriftgröße der Fokuskarte um ~25 % erhöht, damit Inhalte auch auf Konferenzraum-Bildschirmen aus der Ferne mühelos lesbar sind.

---

## 2. Iconography (Ausschließlich Google Material Icons)

Es werden **keine selbst generierten SVGs** und **keinerlei Emojis** verwendet. Jedes Icon stammt direkt aus `MudBlazor.Icons.Material.Outlined` (bzw. `Filled` für aktive Zustände):

| Bedeutung / Element | Google Material Icon (`Icons.Material.Outlined.*`) |
| :--- | :--- |
| Neuer Change (`New Change`) | `AddCircleOutline` |
| Entwurf (`Draft`) | `EditNote` |
| Geplant (`Scheduled` / `InReview`) | `Schedule` |
| Freigegeben (`Approved`) | `ThumbUpOffAlt` oder `Verified` |
| Abgeschlossen (`Completed`) | `CheckCircle` |
| Zurückgerollt (`RolledBack`) | `Undo` |
| Verschoben (`Rescheduled` / `Deferred`) | `EventRepeat` |
| Bilaterale Klärung (`NeedsClarification`) | `QuestionAnswer` |
| Abgebrochen (`Canceled`) | `Cancel` |
| Redebedarf (`DiscussionRequested`) | `PanTool` |
| Notfall (`Emergency`) | `WarningAmber` oder `ReportProblem` |
| Ausfallzeit / Wartung (`MaintenanceWindow`) | `Build` oder `Timer` |
| Sperrzeit (`FreezeWindow`) | `AcUnit` oder `LockClock` |
| Systemabhängigkeit (`Dependency`) | `AccountTree` |
| Referenz-Link (`Reference Link`) | `Link` |
| Duplizieren (`Duplicate`) | `ContentCopy` |
| Störungssuche (`Incident Lookup`) | `ManageSearch` |
| Berichte (`Reports & Audit`) | `Assessment` |
| Kalender-Feed (`.ics`) | `CalendarMonth` |

---

## 3. Wording- & Microcopy-Standards

1. **Ausschließlich Englisch in der gesamten UI:** Alle Navigationselemente, Buttons, Status-Badges, Formularlabels, Tooltips, Validierungsmeldungen und PDF/CSV-Überschriften sind auf Englisch.
2. **Verständlich für nicht-technische Benutzer:** Begriffe wie "Payload", "Race Condition", "Entity", "Circuit", "Ingestion" oder "Pipeline Artifact" gehören **nicht** in die Oberfläche. Stattdessen klare Alltagssprache (`Summary`, `Affected Systems`, `Reference Link`, `Planned Window`, `Rollback Plan`).
3. **Keine KI-typischen Phrasen:** Keine überschwänglichen, belehrenden oder künstlich wirkenden Formulierungen (`"Great job!"`, `"Let's get started!"`, `"AI-powered"`, `"Seamlessly"`, `"No worries!"`). Meldungen sind sachlich, knapp und hilfreich.
4. **Neutralität gegenüber Drittsystemen:** Nie "Jira", "GitLab" oder "Azure DevOps" als feste Labels in der UI verwenden; immer generisch `Reference Link` bzw. `External Link`.

### Konkrete Do / Don't Beispiele

| Kontext | Don't (Vermeiden) | Do (Verbindlicher Standard) |
| :--- | :--- | :--- |
| Empty State (Entwürfe) | *"Your draft inbox is sparkling clean! Start creating awesome changes."* | *"No drafts in your team inbox. Press N to add a change."* |
| Referenz-Link Eingabe | *"Paste Jira Issue or GitLab MR URL"* | *"Paste ticket, pull request, or documentation URL"* |
| Kollisionswarnung | *"Warning! Collision detected in dependency graph!"* | *"Overlap detected: ERP-CORE has another change scheduled in this time window."* |
| Rückmeldungs-Banner | *"Hey team! Looks like you forgot to update these!"* | *"Pending feedback: 2 changes have passed their planned end time."* |
| KI-/Bot-Sprache in Buttons | *"Let's Ship It!"* / *"Magic Clone"* | *"Approve"* / *"Duplicate"* |
| Fehlermeldung (Freeze) | *"Action aborted due to policy violation."* | *"This time window falls within a freeze period. Enter an exception reason to continue."* |

---

## 4. Navigationsstruktur & Ansichts-Blueprints

### 4.1 Linke Hauptnavigation (Collapsible Sidebar)
1. **Changes** (`Icons.Material.Outlined.ListAlt`) – Alltagsansicht mit Tabs: `Upcoming`, `Team Drafts`, `Calendar`, `Recurring Series`.
2. **CAB Meeting** (`Icons.Material.Outlined.Groups`) – Moderations- und Live-Mitlese-Ansicht (`Spotlight Mode` + Agenda-Liste + vergangene Protokolle).
3. **Incident Lookup** (`Icons.Material.Outlined.ManageSearch`) – Störungs-Rückschau (24h/72h/7d + Abhängigkeiten).
4. **Reports & Audit** (`Icons.Material.Outlined.Assessment`) – Management-KPIs, CSV/PDF-Export (sichtbar für alle Rollen, da read-only).
5. **Catalog** (`Icons.Material.Outlined.Dns`) – Systeme, Abhängigkeiten, URL-Regeln, Standorte, Sperrzeiten.
6. **Settings** (`Icons.Material.Outlined.Settings`) – Teams, Benutzer/Rollen, Kalender-Feeds, Instanz-Einstellungen *(Admin)*.

### 4.2 Layout der 3 Kernansichten (Wireframe-Struktur)

```text
+-------------------------------------------------------------------------+
| [SlimCAB]  [Global Search /]                 [+ New Change (N)]  [User] |
+------------+------------------------------------------------------------+
| Changes    |  Pending Feedback Banner (falls überfällige Team-Changes)  |
| CAB Meeting|  [Change Title]  [Completed] [Rolled Back] [Reschedule]    |
| Incident   +------------------------------------------------------------+
| Reports    |                                                            |
| Catalog    |  Hauptbereich der jeweiligen Ansicht                       |
| Settings   |  (z. B. Spotlight-Card + Context-Panel im CAB-Meeting)     |
|            |                                                            |
+------------+------------------------------------------------------------+
```
