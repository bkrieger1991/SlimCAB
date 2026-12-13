# Perspektive 3: Moderator des CAB-Meetings

> **Kernziel:** Ein wöchentliches Abstimmungs-Meeting mit 15–20 Team-Vertretern straff, ruhig und hochgradig strukturiert moderieren – optimiert für Screenshare und Beamer, ohne unleserliche Excel-Tabellen und ohne Abschweifen in technische Detaildiskussionen.

---

## 1. Rollenverständnis & Meeting-Realität

Im CAB-Meeting treffen Entwicklungsteams, Infrastruktur, Schicht-/Betriebsvertreter und ggf. QM zusammen. Die größten Zeitfresser in heutigen Excel-Meetings sind:
* **Unlesbarkeit im Screenshare:** Winzige Zeilen, abgeschnittene Texte, ständiges horizontales Scrollen.
* **Fehlende Priorisierung:** Wichtige Änderungen mit Ausfallzeit werden am Ende unter Zeitdruck besprochen, während harmlose Routine-Punkte am Anfang 15 Minuten kosten.
* **Versacken in Bilateralen:** Zwei Teams diskutieren ein Schnittstellendetail, während 18 andere Personen untätig zuhören.
* **Unsicherheit über Vollständigkeit:** *„Haben wir Team Logistik schon gehört, oder hatten die heute nichts?“*

---

## 2. Funktionale Anforderungen & UX-Konzepte

### 2.1 Screenshare- & Beamer-optimierter „Spotlight-Modus“
Statt einer dichten Liste steht im Moderationsmodus **genau ein Change groß, ruhig und kontrastreich im Zentrum** (`CAB Meeting -> Spotlight`):

* **Zentrale Fokus-Karte (`Current Item`):**
  * Klare Kopfzeile: `Team` (mit dezenter Farbkodierung), `Primary System`, `Category`-Badge (`Standard` / `Normal` / `Emergency`), `Risk`- und `Impact`-Anzeige über **Google Material Icons** (keine Emojis).
  * Große, gut lesbare Typografie für `Title`, `Summary (What & Why)` und `Planned Window` (inkl. betroffener Standorte `Sites` und `DowntimeMinutes`).
  * Sichtbare Indikatoren für `Test Status` und `Rollback Capability`.
  * Direkt klickbare `Reference Links` (öffnen im neuen Tab, falls doch kurz in ein Ticket geschaut werden muss).
* **Kompakte Vorschau (`Up Next`):**
  * Direkt unter oder neben der Fokus-Karte wird der **nächste anstehende Change** samt Teamnamen angezeigt, damit sich die nächste sprechende Person bereits unaufgefordert vorbereiten kann.

### 2.2 Durchgängige Tastatursteuerung für den Moderator
Der Moderator soll nicht mit der Maus kleine Buttons jagen müssen. Eine dezente Shortcut-Leiste am unteren Rand zeigt die aktiven Tasten:

| Taste | Aktion |
| :--- | :--- |
| `ArrowRight` oder `J` | Nächster Agenda-Punkt |
| `ArrowLeft` oder `K` | Vorheriger Agenda-Punkt |
| `A` | Status auf `Approved` setzen & zum nächsten Punkt springen |
| `C` | In den Parkplatz schieben (`NeedsClarification`) & beteiligte Teams wählen |
| `D` | Punkt verschieben (`Deferred`) |
| `F` | Flag `Discussion Requested` umschalten |
| `Space` | Timebox-Timer pausieren / fortsetzen |

### 2.3 Intelligente Agenda-Strukturierung (`Smart Agenda`)
Beim Start eines Meetings (`Start CAB Meeting`) baut SlimCAB automatisch eine 4-stufige Agenda aus allen offenen/geplanten Punkten auf:

1. **Section 1 – `Pending Outcomes` (Offene Rückmeldungen):**
   * Vergangene Changes ohne Abschluss-Status (`Completed` / `RolledBack`). Kurzes Abhaken in den ersten 2 Minuten.
2. **Section 2 – `Emergency Reviews` (Pflicht-Rückblick):**
   * Alle seit dem letzten Meeting durchgeführten `Emergency`-Changes (oder `Flagged as Incident Cause`).
3. **Section 3 – `Scheduled Changes` (Reguläre `Normal`-Changes):**
   * Standardmäßig sortiert nach Kritikalität: zuerst Changes mit `HardFreeze`-Konflikt, `MaintenanceWindow` oder `High`-Risiko, danach reguläre Changes.
   * **Umschaltbar auf `Team Batching`:** Ein Toggle gruppiert alle Changes desselben Teams direkt hintereinander, sodass jeder Team-Vertreter seine Punkte in einem einzigen Redebeitrag abhandeln kann.
4. **Section 4 – `For Information Only` (`Standard`-Changes En-bloc):**
   * Unkritische Routine-Changes stehen gesammelt am Schluss.
   * Jeder Teilnehmer kann vorab oder live ein **`Discussion Requested`**-Flag (`Icons.Material.Outlined.PanTool`) setzen.
   * Alle ungeflaggten Punkte dieses Abschnitts können vom Moderator mit einem Klick auf **`Approve All Remaining`** gemeinsam freigegeben werden.

### 2.4 Live eingeblendeter Konflikt- & Nachbarschafts-Kontext
Rechts neben der Spotlight-Karte zeigt das **`Context & Conflicts`**-Panel automatisch ohne manuelles Suchen:
* **Simultaneous Changes:** Alle anderen Changes im selben Zeitfenster (+/- konfigurierbarer Puffer, z. B. 2 Stunden).
* **Related Systems:** Alle Changes an Systemen, die laut Systemkatalog (`SystemDependency`) vom fokussierten System abhängen oder dieses beeinflussen.
* **Active Freeze Windows:** Alle aktiven Sperrzeiten (`SoftWarning` / `HardFreeze`), die den geplanten Zeitraum oder den Standort berühren.

### 2.5 1-Klick „Parkplatz“ (`Needs Clarification`)
Entsteht im Meeting eine Detaildiskussion zwischen zwei oder drei Teams:
* Moderator drückt `C` (oder klickt `Park for Clarification`).
* Kurzes Popover zur Auswahl der beteiligten Teams (z. B. `ERP Team`, `MES Team`) und optionaler 1-Satz-Notiz (`Clarification Note`).
* Der Change erhält den Status `NeedsClarification`, erscheint prominent im Dashboard der markierten Teams (`Action Required`), wird im Protokoll als offener Punkt vermerkt, und das Meeting springt **sofort ohne Zeitverlust** zum nächsten Punkt.

### 2.6 Dezenter Timeboxing-Indikator
* Pro fokussiertem Change läuft ein unaufdringlicher Fortschrittsbalken mit konfigurierbarem Richtwert (Standard: `90 seconds`).
* Bis 80 % der Zeit neutral/dezent (`Primary`), ab 80 % gedämpftes `Warning`, bei Überziehung ruhiger Farbwechsel auf `Danger`/`Amber` ohne blinkende Animation oder Signalton.
* Hilft dem Moderator, sachlich auf die Zeit hinzuweisen (*„We are over our 90-second slot – let's park this for bilateral clarification“*).

### 2.7 Quick-Tags & Auflagen ohne Tipparbeit (`Approval Conditions`)
Bei der Freigabe kann der Moderator per 1-Klick typische Auflagen anheften (frei konfigurierbare Standard-Chips pro Instanz):
* `Notify Shift Lead`
* `Coordinate with Dependent Team`
* `Confirm Maintenance Window`
* `Verify Backup Before Start`
* Ergänzt um ein optionales Kurzfeld `Moderator Note`. Jede Auflage wird sauber im `AuditEvent` und im Protokoll gespeichert.

### 2.8 Live-Team-Checkliste (`Team Attendance & Completeness`)
Eine kompakte Seitenleiste listet alle aktiven Teams auf und zeigt live ihren Meeting-Status:
* `Reviewed` (`Icons.Material.Outlined.CheckCircle`): Alle Changes dieses Teams wurden besprochen.
* `Pending (N)` (`Icons.Material.Outlined.Schedule`): Noch N offene Punkte in der Agenda.
* `No Changes (0)` (`Icons.Material.Outlined.RemoveCircleOutline`): Team hat nichts eingetragen. Am Ende des Meetings kann der Moderator jedes 0-Change-Team nach kurzer Rückfrage mit 1 Klick als **`Confirmed: No Changes`** abhaken – damit wird niemand vergessen.

### 2.9 Synchronisierter Live-Mitlese-Modus (`Live Follow Mode`)
Da SlimCAB auf **Blazor InteractiveServer** basiert, hält der Server für jeden verbundenen Browser ohnehin eine Live-SignalR-Verbindung:
* Ein leichtgewichtiger In-Memory-Synchronisationsdienst (`MeetingSyncService`) überträgt Änderungen des Moderators (aktuell fokussierter Change, getroffene Entscheidungen, `Discussion Requested`-Flags) **in Echtzeit** an alle geöffneten Browser im Meeting.
* **Vorteil:** Teilnehmer können wahlweise nur auf den Screenshare schauen **oder** im eigenen Browser mitlesen, Links direkt anklicken und während des Meetings auf `Discussion Requested` (`Icons.Material.Outlined.PanTool`) klicken.

### 2.10 „Meeting abschließen“ & Sofort-Protokoll (`Close Meeting & Summary`)
Mit Klick auf `Close Meeting` wird der Zustand der `CabMeeting`-Session eingefroren und ein dauerhaft abrufbares Protokoll erzeugt:
* Zusammenfassung (aufgeteilt in: `Approved Changes`, `Scheduled Downtimes`, `Parked for Bilateral Clarification`, `Deferred / Rejected`, `Emergency Reviews`, `Team Attendance`).
* **1-Klick-Button `Copy Summary (Markdown)`** und `Copy Plain Text` zum Einfügen in das interne Wiki, Chat oder E-Mail-Verteiler – komplett ohne automatischen Mailversand durch die App.
