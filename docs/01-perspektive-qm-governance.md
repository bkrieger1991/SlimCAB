# Perspektive 1: Qualitätsmanagement & IT-Governance (QM)

> **Kernziel:** Nachvollziehbare Change-Dokumentation ohne Zusatzbürokratie, belastbare Nachweise für interne und externe Audits (z. B. ISO 9001, ISO 27001, TISAX, NIS2) sowie klare, aggregierte Auswertungen für das **Reporting nach oben** an IT-Leitung und Geschäftsführung.

---

## 1. Rollenverständnis & Erwartungshaltung

Die QM-Abteilung greift typischerweise nicht operativ in tägliche Deployments ein, sondern trägt die Verantwortung für Prozesskonformität, Nachweisbarkeit und Risiko-Transparenz:

* **Nachweis gegenüber Auditoren:** Wer hat wann welche Änderung an welchem produktionsrelevanten System beantragt, geprüft, freigegeben und mit welchem Ergebnis umgesetzt?
* **Reporting nach oben (Management-Perspektive):** Geschäftsführung und Werkleitung benötigen keine technischen Ticketdetails, sondern verdichtete Kennzahlen und Trends: *Wie stabil laufen Änderungen? Wie hoch ist der Anteil ungeplanter Notfall-Änderungen? Werden Sperrzeiten eingehalten?*
* **Prävention statt Nacharbeit:** Klare Klassifizierung, sichtbare Abhängigkeiten und verbindliche Sperrzeiten sollen Ausfälle am Shopfloor oder bei Monatsabschlüssen im Vorfeld verhindern.

---

## 2. Funktionale Anforderungen im Detail

### 2.1 Lückenloser, unveränderlicher Audit-Trail (`AuditEvent`)
Jede zustandsverändernde Aktion an einem Change, einer Freigabe oder einer Sperrzeit wird append-only protokolliert. Bestehende Audit-Einträge dürfen in der UI und Anwendungsschicht weder bearbeitet noch gelöscht werden.

* **Erfasste Felder pro Ereignis:**
  * `Id` (UUID)
  * `ChangeRequestId` (optional auch für System-/Freeze-Ereignisse über `EntityType` + `EntityId`)
  * `OccurredAtUtc` (exakter UTC-Zeitstempel)
  * `ActorUserId` & `ActorDisplayName` (Snapshot des Namens zum Zeitpunkt der Aktion)
  * `ActorTeamName` (Snapshot)
  * `EventType` (z. B. `Created`, `Updated`, `StatusChanged`, `Approved`, `ConditionAdded`, `Deferred`, `Completed`, `RolledBack`, `FreezeExceptionApproved`, `FlaggedAsIncidentCause`)
  * `Summary` (strukturierte Klartext-Zusammenfassung, z. B. `"Status changed from InReview to Approved"`)
  * `DetailsJson` (kompakte Vorher/Nachher-Änderungen relevanter Felder)
  * `CabMeetingId` (falls die Aktion im Rahmen eines Meetings erfolgte)
* **UI-Darstellung:** Chronologische Timeline auf der Detailseite jedes Changes (`Change History`), filterbar nach Ereignistyp.

### 2.2 Verbindliche Change-Klassifizierung
Jeder Change wird in genau eine der drei Kategorien eingestuft (`ChangeCategory`):

| Kategorie (UI-Label) | Bedeutung & Prozessregel | CAB-Behandlung |
| :--- | :--- | :--- |
| `Standard` | Geringes Risiko, wiederkehrendes Routine-Verfahren ohne Ausfallzeit (z. B. Routine-Patch, Content-/Konfig-Update). | Erscheint gesammelt im Abschnitt `For Information Only`; Freigabe en bloc möglich, sofern kein Team `Discussion Requested` setzt. |
| `Normal` | Reguläre fachliche oder technische Änderung, die Abstimmung zwischen Teams erfordert. | Einzelvorstellung im CAB-Meeting vor der Umsetzung; Statuswechsel auf `Approved` erforderlich. |
| `Emergency` | Zeitkritische Störungsbehebung (Hotfix), die sofort oder außerhalb regulärer Fenster umgesetzt werden musste. | Kann rückwirkend oder unmittelbar erfasst werden. **Erzwingt automatisch** die Platzierung als priorisierter Review-Punkt im nächsten CAB-Meeting (`Post-Implementation Review`). |

### 2.3 Strukturierte Risiko-, Test- & Rollback-Abfrage
Um Compliance-Anforderungen zu erfüllen, ohne Routine-Changes zu überfrachten, werden folgende Indikatoren strukturiert erfasst:

* **Expected Impact (`ImpactLevel`):** `None` (kein Ausfall), `BriefInterruption` (kurze Unterbrechung < 5 Min.), `MaintenanceWindow` (geplantes Wartungsfenster mit Ausfall).
* **Estimated Downtime (`DowntimeMinutes`):** Pflichtfeld, sobald `ImpactLevel != None`.
* **Risk Level (`RiskLevel`):** `Low`, `Medium`, `High`.
* **Test Status (`TestStatus`):** `NotApplicable`, `TestedOnStaging`, `VerifiedInProductionLike`, `Untested` (bei `Untested` + `RiskLevel >= Medium` erscheint ein deutlicher Warnhinweis im Meeting).
* **Rollback Capability (`RollbackCapability`):** `AutomatedOrSimple`, `ManualStepsRequired`, `NoDirectRollback` (z. B. destruktive DB-Migration).
* **Rollback Plan (`RollbackNotes`):** Pflichtfeld bei `High`-Risiko, `MaintenanceWindow` oder `NoDirectRollback`.
* **Affected Sites (`Site`):** Auswahl eines oder mehrerer Werke/Standorte bzw. `Global` (z. B. `Plant 1`, `Plant 2`, `Headquarters`, `All Sites`).

### 2.4 Leichtgewichtiger Systemkatalog ("Mini-CMDB")
Kein überladenes CMDB-Monster, sondern genau die Stammdaten, die für Governance und Risikoabschätzung nötig sind:

* **System (`ManagedSystem`):**
  * `Name`, `Code` (z. B. `ERP-CORE`), `Description`
  * `OwnerTeamId` (eindeutig verantwortliches Team als *System Owner*)
  * `Criticality` (`Low`, `Medium`, `High`, `Critical`) – bei `Critical` gelten strengere Pflichtfelder in der Change-Erfassung
  * `Sites` (betroffene Standorte)
  * `UrlMatchRules` (lokale Präfixe/Regex-Muster zur automatischen System-Vorschlagserkennung beim Einfügen von Links)
  * `IsActive` (Archivierung statt hartem Löschen, damit historische Audit-Daten konsistent bleiben)
* **Gerichtete Abhängigkeiten (`SystemDependency`):**
  * Beziehung `SourceSystem` -> `TargetSystem` mit `DependencyType` (`DependsOn`, `Impacts`) und kurzer Begründung (`Notes`, z. B. `"Real-time label printing queue"`).
  * Ermöglicht sowohl die vorausschauende Konfliktprüfung als auch die rückblickende Störungsanalyse.

### 2.5 Change-Freeze- & Sperrzeiten-Verwaltung (`FreezeWindow`)
* **Attribute:** `Title`, `Reason`, `StartUtc`, `EndUtc`, `Severity` (`SoftWarning` oder `HardFreeze`), `Scope` (`AllSystems`, `SpecificSites`, `SpecificSystems`).
* **Verhalten:**
  * Bei `SoftWarning`: Deutlicher Hinweis bei der Erfassung und im CAB-Meeting; Speichern bleibt normal möglich.
  * Bei `HardFreeze`: Speichern und Freigabe erfordern zwingend eine ausgefüllte `FreezeExceptionReason` (Ausnahmebegründung). Im Audit-Trail wird das Ereignis `FreezeExceptionRequested` / `FreezeExceptionApproved` separat markiert und im Management-Report ausgewiesen.

---

## 3. Management-Reporting ("Nach oben reporten")

Ein zentrales Bedürfnis des Qualitätsmanagements ist die kompakte Aufbereitung für Abteilungsleitung, IT-Governance-Boards und Geschäftsführung. Hierfür wird eine dedizierte Ansicht **`Reports & Audit`** bereitgestellt.

### 3.1 Executive Summary Dashboard (Zeitraum-Filter: Month / Quarter / Year / Custom)
Alle Kennzahlen lassen sich nach Zeitraum, Standort (`Site`), System und Team filtern:

1. **Total Changes:** Gesamtanzahl durchgeführter Changes, aufgeschlüsselt nach Kategorie (`Standard` / `Normal` / `Emergency`).
2. **Change Success Rate / Change Failure Rate (CFR):** Anteil der Changes mit Status `RolledBack` oder Flag `CausedIncident = true` im Verhältnis zu allen abgeschlossenen Changes (DORA-/ITIL-Kernmetrik).
3. **Emergency Change Ratio:** Prozentualer Anteil ungeplanter `Emergency`-Changes (Indikator für Prozessstabilität und Planbarkeit).
4. **Freeze Compliance & Exceptions:** Anzahl der Changes innerhalb von `HardFreeze`-Fenstern inkl. Liste der erteilten Ausnahmen und Begründungen.
5. **Feedback Completion Rate:** Anteil abgeschlossener Changes, für die innerhalb der definierten Frist eine Rückmeldung (`Completed` / `RolledBack`) vorliegt (zeigt Prozessdisziplin).
6. **Average Lead Time:** Durchschnittliche Vorlaufzeit zwischen Change-Erstellung und geplantem Startzeitpunkt (trennt kurzfristige Ad-hoc-Aktionen von sauber geplanten Änderungen).
7. **CAB Attendance & Protocol Coverage:** Übersicht der durchgeführten CAB-Meetings inklusive Bestätigungsquote der Teams.

### 3.2 Exportformate auf Knopfdruck
* **Structured PDF Management Report (`Export PDF Report`):**
  * Sauber formatierter, druckfertiger Bericht (via MIT-lizenzierter Bibliothek `PdfSharpCore` / `PDFsharp` ohne externe Cloud-Dienste) für das monatliche/quartalsweise Management-Review:
  * Deckblatt/Kopfdaten (Zeitraum, Filter, Erstellungszeitpunkt, Ersteller), KPI-Übersichtstabelle, Auflistung aller `Emergency`-Changes, Liste aller `RolledBack`-/Incident-Changes sowie aller `Freeze Exceptions` inklusive Begründungen.
* **Raw Audit CSV Export (`Export CSV`):**
  * Vollständiger, UTF-8-BOM-kompatibler Export (damit Excel und Analysewerkzeuge Umlaute/Sonderzeichen sauber öffnen) mit allen Change-Metadaten, Freigabestatus, Meeting-Datum, Auflagen, Durchführungsstatus und Incident-Markierung zur Weiterverarbeitung oder Archivierung durch Auditoren.
* **Single-Change Audit Dossier (`Export Audit Log`):**
  * Export der vollständigen `AuditEvent`-Historie eines einzelnen Changes als nachweisbares Einzelprotokoll bei gezielten Audit-Stichproben.

---

## 4. Governance-Rollen & Berechtigungen

| Rolle | Typische Personen | Befugnisse in SlimCAB |
| :--- | :--- | :--- |
| `Viewer` | Geschäftsführung, Auditoren, Fachabteilungen | Lesezugriff auf Changes, Kalender, Systemkatalog, `Reports & Audit` (inkl. PDF/CSV-Export). |
| `TeamMember` | Entwickler, Betriebs-Admins | Alle `Viewer`-Rechte + Erstellen/Bearbeiten/Klonen/Abschließen von Changes, Setzen von `Discussion Requested`. |
| `Moderator` | CAB-Leitung, Change Manager, QM | Alle `TeamMember`-Rechte + Durchführen/Abschließen von CAB-Meetings, Freigaben/Auflagen setzen, Freeze-Ausnahmen genehmigen, Incident-Markierung setzen/korrigieren. |
| `Admin` | IT-Leitung, QM-Admin, Plattform-Team | Alle `Moderator`-Rechte + Verwaltung von Teams, Standorten, Systemkatalog, Abhängigkeiten, URL-Regeln, Sperrzeiten und Benutzern. |

> **Audit-Prinzip:** Auch ein `Admin` kann keine `AuditEvent`-Einträge editieren oder löschen. Statt harter Löschungen von Changes oder Systemen werden Zustände wie `Canceled` bzw. `IsActive = false` verwendet.
