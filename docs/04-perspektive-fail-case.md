# Perspektive 4: Störungsfall & Incident-Analyse (Fail-Case)

> **Kernziel:** Tritt im Produktivsystem oder am Shopfloor eine Störung auf, zählt jede Minute. Betriebs- und Support-Teams müssen ohne Suchen durch komplexe Menüs sofort erkennen, welche Changes kürzlich an dem betroffenen System – **oder an vorgelagerten bzw. abhängigen Nachbarsystemen** – durchgeführt wurden.

---

## 1. Rollenverständnis & Stress-Szenario

* **Montagmorgen, 06:30 Uhr:** Eine Produktionslinie meldet Ausfall der Etikettierung oder verzögerte Auftragsrückmeldungen im ERP.
* **Zeitdruck & Stress:** Die Person am Telefon kennt möglicherweise weder alle Teamnamen noch technische Repository-Namen. Sie weiß nur: *„System X (oder Werk 2) hat seit heute Nacht ein Problem.“*
* **Typische Lücke herkömmlicher Listen:** Man sucht nach Änderungen an System X und findet nichts – weil die eigentliche Ursache ein nächtliches Datenbank- oder Netzwerk-Update an einem **Nachbarsystem Y** war, von dem System X abhängt.

---

## 2. Funktionale Anforderungen & UX-Konzepte

### 2.1 Dedizierter Schnellzugriff: `Incident Lookup`
* **Prominente Platzierung:** Eigener Top-Level-Navigationspunkt `Incident Lookup` (`Icons.Material.Outlined.Troubleshoot` oder `Icons.Material.Outlined.ManageSearch`) ganz oben im Hauptmenü sowie globales Tastenkürzel `/` aus jeder Ansicht heraus.
* **Zero-Scroll-Einstieg:** Die Such- und Filterleiste steht fixiert am oberen Rand, die Ergebnisse laden unmittelbar beim Wählen der Filter ohne zusätzlichen „Search“-Klick.

### 2.2 Zeitfenster-Schnellauswahl (`Lookback Window`)
Ein-Klick-Chips für die typischen Rückschau-Zeiträume (berechnet ab aktuellem UTC-Zeitpunkt):
* `Last 24 Hours`
* `Last 72 Hours` **(Standard-Voreinstellung)**
* `Last 7 Days`
* `Custom Range` (Start-/Endzeitpunkt frei wählbar)

Berücksichtigt werden alle Changes, deren `ActualCompletedAtUtc`, `PlannedStartUtc` oder `PlannedEndUtc` in das gewählte Fenster fällt (ausgenommen `Draft` und `Canceled`, optional umschaltbar).

### 2.3 System- & Abhängigkeits-Rückwärtssuche (`Blast Radius Lookup`)
Wählt der Benutzer ein System (z. B. `Label Printing` oder `MES Core`), liefert die Suche **zwei klar getrennte Ergebnisgruppen**:

1. **Direct Changes on Selected System:**
   * Alle Changes, bei denen das gewählte System als `PrimarySystem` oder `SecondarySystem` eingetragen ist.
2. **Related System Changes (Dependency Graph):**
   * Alle Changes an Systemen, von denen das gewählte System laut Systemkatalog (`SystemDependency`) abhängt (**Upstream**, z. B. DB, Auth, Netzwerk, Schnittstelle) oder die auf das gewählte System einwirken (**Impacts**).
   * **Konfigurierbare Suchtiefe:** Toggle zwischen `1 Hop (Direct Dependencies)` *(Standard)* und `2 Hops (Extended Dependencies)` inklusive Anzeige des Abhängigkeits-Pfads (z. B. `ERP-CORE -> EDI-GATEWAY -> MES-SHOPFLOOR`).

### 2.4 Hochfrequenz-Filter & Volltextsuche
Für eine Eingrenzung in Sekunden stehen direkt nebeneinander bereit:
* **Site / Plant Filter:** Alle Standorte oder gezielt z. B. `Plant 2` (filtert system- und changebezogen).
* **Status Filter:** Chips für `Completed`, `Rolled Back`, `In Progress / Scheduled`, `Emergency Only`.
* **Instant Text Search:** Sofortige Suche über `Title`, `Summary`, `RollbackNotes` und `ReferenceLinks` (URLs & Labels).

### 2.5 Verdichtete Störungs-Ergebniskarte (sofort handlungsfähig)
Im Störungsfall will niemand erst fünf Untertabs öffnen. Jede Ergebniszeile/-karte in `Incident Lookup` zeigt auf einen Blick:
* **Zeitstempel:** Geplant vs. Tatsächliche Umsetzung (`Executed 6h ago` + exakte Uhrzeit).
* **System & Beziehung:** `Primary System` + Badge `Direct` oder `Upstream Dependency via <System>`.
* **Verantwortliches Team & Ansprechpartner:** Name des Teams + Namen der einreichenden/ausführenden Person (damit man sofort weiß, wen man anrufen oder anschreiben muss).
* **Was wurde geändert (`Summary`):** Vollständig lesbar, nicht abgeschnitten.
* **Rollback-Fähigkeit & Rollback-Schritte:** Sofort sichtbarer Badge (`Simple Rollback`, `Manual Steps`, `No Direct Rollback`) und bei Aufklappen bzw. direkter Anzeige die hinterlegte `RollbackNotes`.
* **Klickbare `Reference Links`:** Direkter Absprung in den betroffenen PR, Commit oder das Ticket im Primärsystem.

### 2.6 Störungs-Zuordnung & Lern-Schleife (`Flag as Incident Cause`)
Hat das Betriebsteam einen Change als Auslöser (oder Teilursache) identifiziert:
* **1-Klick-Aktion `Flag as Incident Cause`** direkt an der Ergebniskarte (verfügbar für `Moderator`, `Admin` und optional `TeamMember` des betroffenen/owner-nahen Teams).
* Öffnet einen kompakten Dialog mit zwei optionalen Feldern:
  * `Incident Reference Link` (z. B. Link zum Störungsticket im eigenen Helpdesk)
  * `Incident Notes` (kurze Beschreibung der Auswirkung)
* **Auswirkungen der Markierung:**
  1. Schreibt ein unveränderliches `AuditEvent` (`FlaggedAsIncidentCause`).
  2. Erhöht automatisch die **Change Failure Rate (CFR)** im QM-Management-Reporting.
  3. Platziert den Change automatisch im Bereich `Emergency & Incident Reviews` auf der Agenda des **nächsten CAB-Meetings**, damit das gesamte Team daraus lernen kann (z. B. fehlende Abhängigkeit im Systemkatalog ergänzen).

---

## 3. Nicht-funktionale Anforderungen für den Fail-Case

* **Geschwindigkeit:** Abfragen der letzten 72 Stunden inklusive 2-Hop-Abhängigkeitsauflösung müssen in **unter 200 ms** antworten (abgesichert durch zusammengesetzte Datenbank-Indizes auf `PlannedStartUtc`, `ActualCompletedAtUtc`, `Status` und `ManagedSystemId`).
* **Verfügbarkeit ohne Hürde:** Die Ansicht `Incident Lookup` muss für alle angemeldeten Benutzer (`Viewer` bis `Admin`) sofort lesbar sein – im Produktionsnotfall darf keine unnötige Rechte-Schranke das Auffinden der letzten Changes blockieren.
* **Lesbarkeit bei Nacht/Bereitschaft:** Das ruhige, dunkle Farbschema vermeidet Blendung im Bereitschafts-Einsatz, hebt aber `Emergency`-Changes, `RolledBack`-Einträge und `NoDirectRollback`-Hinweise kontraststark hervor.
