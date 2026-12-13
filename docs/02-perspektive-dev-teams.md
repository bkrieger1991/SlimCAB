# Perspektive 2: Software-Entwicklungsteams & IT-Betrieb

> **Kernziel:** Die Change-Erfassung wird im Entwickleralltag oft als notwendiges Übel empfunden. Jede zusätzliche Klick-Hürde gefährdet die Datenqualität. Ein Routine-Change muss sich in **unter 30 Sekunden** erfassen lassen – ohne API-Tokens, ohne CI/CD-Zwang und mit minimalem Formular-Aufwand.

---

## 1. Rollenverständnis & Schmerzpunkte

* **Kontextwechsel vermeiden:** Entwickler arbeiten in ihren Repositories, Issue-Trackern und Pipelines. Sie wollen dort nicht noch Change-IDs in Commit-Messages pflegen oder komplexe ITSM-Masken ausfüllen.
* **Kein doppeltes Ticketsystem:** Beschreibung des Codes oder fachliche Reviews gehören nicht erneut abgetippt in SlimCAB. Es reicht eine knappe, verständliche Zusammenfassung für andere Teams (*„Was ändert sich und warum?“*) plus ein eingefügter Link (`Reference Link`).
* **Vergesslichkeit im Sprint:** Änderungen werden oft Dienstag umgesetzt oder für nächste Woche geplant, das CAB-Meeting ist aber erst am Donnerstag. Wenn man Ideen nicht sofort als schnellen Entwurf ablegen kann, gehen sie bis zum Meeting unter.

---

## 2. Funktionale Anforderungen & UX-Konzepte

### 2.1 Globale Schnelleingabe (`Quick Add`) unter 30 Sekunden
* **Zugriff:** Über den globalen Button `New Change` in der Kopfzeile oder das globale Tastenkürzel `N` (sofern kein Eingabefeld fokussiert ist) öffnet sich sofort ein schlankes Drawer-/Modal-Formular.
* **Intelligente Vorbelegungen:**
  * `Submitting Team` ist automatisch auf das Team des angemeldeten Benutzers vorbelegt.
  * Im `System`-Dropdown (mit Fuzzy-Suche) erscheinen die **3–5 Stammsysteme des eigenen Teams** angepinnt ganz oben (`Your Team Systems`), darunter alphabetisch alle übrigen Systeme.
  * **Schnellwahl-Chips für das Zeitfenster (`Planned Window`):** Ein Klick auf vordefinierte Chips wie `Tomorrow 06:00`, `Next Maintenance Window`, `Next Tuesday 07:00` oder `Next Week` füllt Start- und Standarddauer (z. B. 30 Min.) sofort aus – manuelle Datumsauswahl bleibt jederzeit möglich.

### 2.2 Minimale Pflichtfelder + Progressive Disclosure
Im Grundzustand zeigt das Formular **nur 5 kompakte Bereiche** (`Routine View`):
1. `Reference Links` (optional ganz oben: URL einfügen -> erkennt ggf. automatisch das System!)
2. `Primary System` (Pflichtfeld)
3. `Title` (kurzer, sprechender Titel, Pflichtfeld)
4. `Summary (What & Why)` (kompaktes Textfeld, max. 2–3 Sätze empfohlen, Pflichtfeld)
5. `Planned Window` (Start/Ende inkl. Schnellwahl-Chips; bei Entwürfen optional)

**Dynamisches Aufklappen (`Progressive Disclosure`):**
Erweiterte Governance-Felder (`Downtime Duration`, `Rollback Plan`, `Test Status`, `Affected Sites`, `Stakeholders to Notify`, `Freeze Exception Reason`) bleiben standardmäßig eingeklappt hinter einem dezenten Toggle `Additional Details`. Sie **klappen automatisch auf**, sobald eine der folgenden Bedingungen eintritt:
* `Impact` wird auf `BriefInterruption` oder `MaintenanceWindow` gesetzt,
* `Risk Level` wird auf `High` gesetzt,
* `Category` ist `Emergency`,
* das gewählte System hat `Criticality == Critical`,
* oder es liegt ein Konflikt mit einem `HardFreeze`-Fenster vor.

### 2.3 Generisches Paste-and-Go für Referenz-Links (`Reference Link`)
* **Kein Vendor-Lock-in:** Die UI spricht ausschließlich neutral von `Reference Links` (z. B. Label `Paste ticket, pull request, or documentation URL`). Es gibt keine fest verdrahteten Bezeichnungen wie "Jira" oder "Azure DevOps" in der UI.
* **Reibungsloses Einfügen:**
  * Entwickler fügen eine oder mehrere URLs per `Ctrl+V` in das Eingabefeld ein und bestätigen mit `Enter` (oder beim Verlassen des Feldes).
  * Optional kann ein kurzer Anzeigetext (`Link Label`) angegeben oder automatisch aus dem URL-Muster abgeleitet werden.
* **Lokale URL-Muster-Erkennung (Zero-Integration):**
  * Im Systemkatalog hinterlegte `UrlMatchRule`-Einträge (Präfix- oder einfache Regex-Muster, z. B. `*/mes/label-printing/*` -> System `Label Printing`) werden **lokal im Server/Browser** ausgewertet.
  * Treffer schlagen das passende `Primary System` automatisch vor (falls noch leer) und generieren ein lesbares Kurzlabel (z. B. `PR #142` oder `Work Item #4812`) – **ohne jede HTTP-Abfrage an Drittsysteme**.
  * Unterstützt ein Change mehrere Repositories oder Tickets, können beliebig viele `Reference Links` angehängt werden.

### 2.4 Team-Entwürfe ("Team Inbox / Drafts") unter der Woche
* **5-Sekunden-Merker (`Save as Draft`):** Während des Sprints können Entwickler jederzeit eine URL + Stichwort als `Draft` speichern – **noch ohne geplantes Datum**.
* **Team-Posteingang:** In der Ansicht `Changes -> Team Drafts` sieht das Team alle eigenen Entwürfe gesammelt.
* **Meeting-Vorbereitung:** Vor dem CAB-Meeting zieht ein Teammitglied reife Entwürfe per 1-Klick (`Schedule for CAB`) auf ein konkretes Zeitfenster und ändert den Status damit von `Draft` auf `Scheduled`.

### 2.5 1-Klick-Klonen & Wiederkehrende Serien (`Templates & Series`)
* **1-Klick-Klonen (`Duplicate`):** Jeder vergangene oder aktuelle Change lässt sich mit einem Klick klonen. Übernommen werden `PrimarySystem`, `SecondarySystems`, `Category`, `ImpactLevel`, `RiskLevel`, `RollbackNotes`, `AffectedSites` und `Title` (mit optionalem Prefix/Hinweis); zurückgesetzt werden Datum/Zeitfenster, `ReferenceLinks` (optional übernehmbar) und Status (`Draft` oder `Scheduled`).
* **Wiederkehrende Serien (`Recurring Series`):** Für regelmäßige Release-Zyklen (z. B. *„Every 2nd Thursday 17:00 – WMS Sprint Release“* oder monatlicher Patchday) können Teams Vorlagen mit Wiederholungsmuster anlegen.
  * Die App erzeugt automatisch vorbereitete Entwürfe für den kommenden Zyklus.
  * Fällt ein Termin aus, genügt 1 Klick auf `Skip This Occurrence` statt manuellem Löschen.

### 2.6 Live-Kollisions- & Sperrzeit-Warnung bei der Eingabe
Bereits während Datum und System gewählt werden, prüft die UI live im Hintergrund gegen vorhandene Daten:
* **System-Kollision:** *„Another change on ERP-CORE is scheduled in this window (Team Finance, 06:00–07:00).“*
* **Abhängigkeits-Warnung:** *„Dependent system MES-SHOPFLOOR has a simultaneous change.“*
* **Sperrzeit-Warnung:** *„Overlaps with freeze window: Month-End Closing (Hard Freeze).“*
* Wichtig: Die Warnung blockiert Routine-Arbeit nicht unnötig (`SoftWarning` und Parallel-Changes bleiben speicherbar), macht Konflikte aber sofort sichtbar, noch bevor das Meeting beginnt.

### 2.7 Pull-basiertes Rückmeldungs-Banner (ohne E-Mail-Spam)
* Statt E-Mail-Erinnerungen oder Chat-Bots zeigt SlimCAB beim Öffnen der App ganz oben ein kompaktes Banner für alle Changes des eigenen Teams, deren `PlannedEndUtc` überschritten ist und die noch keinen Endstatus haben:
  * Pro Eintrag drei direkte 1-Klick-Buttons (mit Google Material Icons, ohne Text-Wüste):
    * `Completed` (`Icons.Material.Outlined.CheckCircle`)
    * `Rolled Back` (`Icons.Material.Outlined.Undo`)
    * `Reschedule` (`Icons.Material.Outlined.Event`)
* Bei `Rolled Back` öffnet sich ein kurzes Pflicht-Input für den Grund (1 Satz), um QM- und Incident-Daten sauber zu halten.

### 2.8 Passive Kalender- & Automatisierungs-Feeds (`.ics` & JSON)
* **iCal-Abonnements (`.ics`):** Bereitstellung lesbarer, anonymisierter oder token-geschützter URLs (ohne Login-Hürde im Kalender-Client über optionalen Read-Only Feed-Token konfigurierbar):
  * Gesamt-IT (`All Changes`)
  * Nur Ausfallzeiten (`Maintenance & Downtimes Only`)
  * Pro Team (`Team Filter`)
  * Pro System oder Standort (`System / Site Filter`)
* **Read-Only JSON Feed:** Optionaler Endpunkt (mit Read-Only Token), falls interne Teams eigene Benachrichtigungen oder Dashboards per Pull abrufen möchten, ohne dass SlimCAB ausgehende Webhooks verwalten muss.

---

## 3. Ziel-Workflow im Entwickleralltag (Zusammenfassung)

1. **Während der Arbeit:** PR/Ticket-URL kopieren -> `N` drücken -> URL einfügen (System wird vorgeschlagen) -> 1-Zeilen-Titel + Kurztext eingeben -> `Save as Draft` (Dauer: ~10 Sekunden).
2. **Vor dem CAB-Meeting:** In `Team Drafts` die fertigen Punkte prüfen -> Zeitfenster-Chip klicken -> Kollisionshinweis kurz prüfen -> `Schedule` (Dauer: ~10 Sekunden pro Punkt).
3. **Nach der Umsetzung:** App öffnen -> im oberen Banner auf `Completed` klicken (Dauer: 2 Sekunden).
