# PROJECT.md – Lightweight IT Change Coordination & CAB Meeting App

> **Status:** Konzept- & Planungsphase  
> **Lizenz-Ziel:** Free & Open Source (FOSS)  
> **Betriebsmodell:** Self-Hosted (Docker / Single-Container-Fokus)  
> **Arbeitstitel:** `SlimCAB` *(Namenskandidaten siehe Abschnitt 1.2)*

---

## 1. Projektvision & Kontext

### 1.1 Ausgangslage & Problemstellung
In größeren internen IT-Abteilungen (Referenzszenario: **~100 Mitarbeitende, interne Softwareentwicklung & IT-Betrieb im produzierenden Gewerbe**) arbeiten zahlreiche spezialisierte Teams parallel an kritischen Systemen (z. B. ERP, MES, WMS/Logistik, BDE/MDE am Shopfloor, Schnittstellen/EDI, Netzwerk/Infrastruktur, BI).

Um **Querbeeinflussungen, ungeplante Ausfälle am Band und Kollisionen** (z. B. mit Schichtbetrieb, Wartungsfenstern oder Monatsabschlüssen) zu verhindern, gibt es ein regelmäßiges Abstimmungs-Meeting (methodisch ein schlankes **CAB – Change Advisory Board**):
* Von jedem Team nimmt mindestens eine vertretende Person teil.
* Jedes Team stellt kurz vor, welche Software- oder Systemänderungen („Changes“) für die nächsten Tage geplant sind.
* Andere Teams können Bedenken äußern, Abhängigkeiten anmerken oder Vorbedingungen klären.

**Der Schmerzpunkt heute:**  
Solche Übersichten werden vielerorts in geteilten **Excel-Listen** gepflegt – ab einer gewissen Abteilungsgröße ein massiver Engpass (gesperrte Dateien, zerschossene Filter, winzige Schrift im Screenshare, fehlende Historie, keine automatische Konflikt- oder Abhängigkeitsprüfung).

**Die Marktlücke im Open-Source-Ökosystem:**
* **Klassische Open-Source-ITSM-Suiten** (*iTop, GLPI, OTOBO*) sind mächtige Monolithen mit Helpdesk und tiefer CMDB – viel zu schwerfällig, wenn Entwicklungsteams ihre Tickets, Pull Requests und Dokumentationen längst in Jira, GitLab, GitHub, Azure DevOps oder Wikis pflegen.
* **Generische Tabellen-Baukästen** (*Baserow, NocoDB, Nextcloud Tables*) ersetzen nur Excel im Browser, bieten aber weder System-Abhängigkeiten noch Freeze-Zeiten oder einen dedizierten Meeting-/Moderationsmodus.
* **Changelog-Tools** (*Openchangelog* u. Ä.) richten sich rückblickend an Endkunden (Release Notes), nicht vorausschauend an die interne Betriebs- und Teamkoordination.

**Ziel dieses Projekts:**  
Eine fokussierte, moderne, selbstgehostete Web-App, die **genau eine Aufgabe exzellent löst**: *Wer ändert wann was an welchem System und warum – und wie besprechen wir das im Meeting so schnell, klar und verlässlich wie möglich?*

---

### 1.2 Namenskandidaten
Unabhängig vom finalen Eigennamen sollte im GitHub-Untertitel zur Auffindbarkeit stehen:  
*„Lightweight IT Change Management, CAB Meeting & Deployment Coordination App“*.

* **Klar & IT-nah:** `SlimCAB`, `OpenCAB`, `ChangeSync`, `ForeLog` / `AheadLog` *(das vorausschauende Gegenstück zum Changelog)*
* **Technik- & Produktions-Metaphern:** `Interlock` *(gegenseitige Verriegelung gegen Kollisionen)*, `CrossCheck` *(Kurz-Check vor dem Start)*, `Clearance` / `Greenlight`, `ShiftLog` *(Wortspiel: Änderung + Schichtbetrieb)*, `BlastRadius`

---

## 2. Architektur-Prinzipien & Bewusste Abgrenzung (Anti-Goals)

Diese Leitplanken sind verbindlich für alle weiteren Planungs- und Architekturentscheidungen, damit die App schlank, realistisch einführbar und wartbar bleibt:

1. **Zero-Integration & „Pull statt Push“:**
   * **Keine aktive Anbindung an externe Drittsysteme nötig:** Kein API-Zugriff auf private Git-Repositories (GitHub/GitLab/Azure DevOps), keine Jira-API-Tokens, keine MS-Teams-/Slack-Bots und kein Zwang zu einem SMTP-Server.
   * **Grund:** In größeren Unternehmen scheitern interne Tools oft wochenlang an Security-Freigaben, Entra-ID-App-Registrierungen, Token-Rotationen und Firewall-Anträgen. Ein komplett autarker Container ohne ausgehende Verbindungen lässt sich in 5 Minuten starten und problemlos durch die IT-Security bringen.
2. **Keine künstliche CI/CD-Korrelationslogik:**
   * Kein Zwang, Change-IDs in Git-Commits, Branch-Namen oder Pipelines zu verankern, um Changes automatisiert abzuhaken. Ein fachlicher Change umfasst in der Praxis oft mehrere Repos, Konfigurationsänderungen oder manuelle DB-Schritte.
3. **Kein zweites Ticketsystem:**
   * Fachliche Diskussionen, Code-Reviews und Detail-Dokumentationen bleiben in den Primärsystemen der Firma und werden im Change lediglich per **URL-Referenz** verlinkt.
4. **Schneller als Excel:**
   * Die Akzeptanz der Entwicklungsteams steht und fällt mit der Eingabegeschwindigkeit. Ein Routine-Change muss sich in **unter 30 Sekunden** ohne Formular-Bürokratie eintragen lassen.
5. **Triviales Self-Hosting:**
   * Einfaches Deployment via `docker compose up` mit minimalen Ressourcenanforderungen und ohne komplexe Infrastruktur-Abhängigkeiten.

---

## 3. Funktionale Anforderungen nach Perspektiven

### 3.1 Perspektive A: IT-Teams (Reibungslose Erfassung & Pflege im Alltag)
*Ziel: Die oft als lästig empfundene Pflege maximal vereinfachen – komplett ohne externe API-Tokens oder Bots, rein über clevere Browser-UX.*

1. **Lokales URL-Muster-Erkennen (ohne API & ohne Auth):**
   * Im Systemkatalog können einfache URL-Muster/Präfixe hinterlegt werden (z. B. `gitlab.intern/mes/etikettendruck*` -> System *Etikettendruck*).
   * Beim Einfügen eines Links (PR, Merge Request, Ticket, Wiki-Doku) erkennt die App rein per String-/Regex-Abgleich im Browser den Link-Typ (z. B. `GitLab MR !142`) und wählt das passende Zielsystem automatisch vor.
2. **Inline-Schnelleingabe („Todo-App-UX“ statt Dialog-Marathon):**
   * Direkt erreichbare 1-Zeilen-Schnellerfassung (Tastenkürzel, z. B. `N`), Fuzzy-Suche für Systeme, Schnellwahl-Chips für typische Zeitfenster (*„Morgen 06:00“*, *„Do Wartungsfenster“*, *„Nächste Woche Di“*).
   * Das eigene Team ist vorbelegt; die **3–5 Stammsysteme des eigenen Teams** stehen im System-Auswahlfeld ganz oben.
3. **Dynamische Formulare (Progressive Disclosure):**
   * Für unkritische Routine-Changes reichen die Kernfelder (*System, Titel/Warum, Zeitfenster, Referenz-Link*).
   * Zusatzfelder (*Rollback-Strategie, zu informierende Schicht/Fachabteilung, Downtime-Dauer*) klappen erst auf, wenn z. B. *„Downtime = Ja“*, ein erhöhtes Risiko oder ein hochkritisches Produktionssystem gewählt wird.
4. **„Merker / Team-Entwurf“-Korb unter der Woche:**
   * Entwickler können jederzeit während des Sprints in 5 Sekunden einen unfertigen Merker (*Stichpunkt + PR-Link*, noch ohne fixes Datum) in den internen Korb ihres Teams werfen.
   * Vor dem Meeting zieht das Team reife Entwürfe einfach auf ein Zieldatum und setzt sie damit auf die offizielle Meeting-Agenda.
5. **1-Klick-Klonen & Wiederkehrende Serien-Slots:**
   * Vergangene Changes lassen sich mit einem Klick duplizieren (*System, Risiko, Standorte, Rollback-Notiz bleiben erhalten – nur Datum & Link anpassen*).
   * Für feste Release-Zyklen (z. B. *„Jeden 2. Donnerstag 17:00 Uhr: Sprint-Release WMS“* oder *Patchday*) können Serien angelegt werden, die automatisch vorbereitete Entwürfe für die jeweilige Woche erzeugen (inkl. 1-Klick *„Fällt diese Woche aus“*).
6. **Sofortige Kollisionswarnung beim Eintragen:**
   * Schon während der Datumswahl zeigt die UI live an, falls im selben Zeitraum bereits andere Changes am selben System, an abhängigen Nachbarsystemen oder während einer Sperrzeit (Freeze) geplant sind.
7. **„Offene Rückmeldungen“-Banner beim Öffnen (Pull statt Push-Reminder):**
   * Öffnet ein Teammitglied die App, zeigt ein kompaktes Banner ganz oben alle eigenen Changes, deren Zeitfenster bereits verstrichen ist, mit drei direkten 1-Klick-Buttons: `[✅ Erfolgreich]` `[⏪ Rollback]` `[📅 Verschoben]`.
   * Nicht abgehakte Punkte landen automatisch als kurzer erster Rückmelde-Block im nächsten Meeting.
8. **Passive Feeds (`.ics`-Kalender & RSS/JSON):**
   * Bereitstellung lesbarer iCal-URLs (gefiltert nach Gesamt-IT, nur Downtimes, pro Team oder pro System/Werk) zum direkten Abonnieren in Outlook/Kalender-Clients – ganz ohne Server-Push.
   * Optionaler RSS-/JSON-Feed, falls ein Unternehmen extern eigene Automationen (z. B. PowerAutomate) anbinden möchte, ohne die App selbst aufzublähen.

---

### 3.2 Perspektive B: Meeting-Moderator (Dedizierte Moderations- & Live-Ansicht)
*Ziel: Ein Meeting mit 15–20 Team-Vertretern straff, fokussiert, gut lesbar und ohne Abschweifen durchführen.*

1. **Screenshare- & Beamer-optimierter „Spotlight-Modus“:**
   * Statt einer überladenen Tabelle steht genau **ein Change groß und kontrastreich im Fokus** (Team, System, Zeitfenster, Warum/Kurzbeschreibung, Risiko/Downtime, klickbare Links), flankiert von einer kompakten Vorschau (*„Als Nächstes dran“*), damit sich die nächste sprechende Person vorbereiten kann.
   * Durchgängige Tastatursteuerung für den Moderator (z. B. Weiter/Zurück, Freigabe, Parken, Quick-Tag).
2. **Intelligente Agenda-Strukturierung (Smart Agenda):**
   * **Offene Rückmeldungen zuerst:** Kurzes Abhaken vergangener Changes ohne Ergebnis-Status.
   * **Risiko-Priorisierung:** 1. Nachträgliche *Emergency-Changes / Hotfixes* (Pflicht-Rückblick), 2. *Changes mit Downtime, Sperrzeit-Konflikt oder hohem Risiko*, 3. *Normale Changes*.
   * **Team-Batching (umschaltbar):** Bündelung aller Changes eines Teams direkt hintereinander, damit ein Team-Vertreter alle Punkte in einem Redebeitrag abhandeln kann.
   * **En-bloc-Fast-Track für Standard-Changes:** Unkritische Routine-Changes stehen gesammelt am Ende unter *„Zur Kenntnisnahme“* und können gemeinsam mit einem Klick durchgewunken werden – es sei denn, jemand hat vorab oder live ein **„Redebedarf ✋“**-Flag an einen Eintrag gesetzt.
3. **Live eingeblendeter Konflikt- & Nachbarschafts-Kontext:**
   * Zum aktuell fokussierten Change zeigt eine kompakte Tages-/Schicht-Timeline automatisch alle **zeitgleichen Changes anderer Teams**, **abhängige Systeme** laut Systemkatalog sowie aktive **Freeze-/Schichthinweise**.
4. **1-Klick „Parkplatz“ (Bilaterale Klärung außerhalb des Meetings):**
   * Entsteht zwischen zwei Teams eine Detaildiskussion, markiert der Moderator den Change mit einem Klick als *„Bilaterale Klärung nötig“* und wählt die beteiligten Teams aus (z. B. *Team ERP + Team MES*).
   * Der Change erhält den Status *„Unter Vorbehalt / Klärung offen“* (erscheint prominent auf dem Dashboard beider Teams), und das Meeting springt ohne Zeitverlust zum nächsten Punkt.
5. **Dezenter Timeboxing-Indikator:**
   * Optischer, unaufdringlicher Fortschrittsbalken pro besprochenem Change (konfigurierbarer Richtwert, z. B. 60–90 Sekunden), der bei deutlicher Überziehung die Farbe wechselt und dem Moderator hilft, Diskussionen sachlich abzukürzen.
6. **Quick-Tags & Auflagen ohne Tipparbeit:**
   * Vorgefertigte 1-Klick-Chips für typische Meeting-Ergebnisse: `[Freigegeben]`, `[Info an Schichtleitung nötig]`, `[Vorab-Test mit Nachbarteam]`, `[Wartungsfenster bestätigen]`, `[Abgelehnt / Verschoben]`, ergänzt um ein optionales Kurz-Notizfeld.
7. **Live-Team-Checkliste („Anwesenheit & Vollständigkeit“):**
   * Kompakte Leiste aller registrierten Teams am Rand: Zeigt live, welche Teams bereits besprochen wurden und welche Teams für diese Runde **0 Changes** eingetragen haben (ermöglicht am Ende eine 10-Sekunden-Kontrollfrage + 1-Klick-Bestätigung *„Keine Änderungen gemeldet“*).
8. **„Meeting abschließen“ & Sofort-Protokoll:**
   * Erzeugt zum Abschluss eine sauber formatierte Zusammenfassung (Markdown / Text zum Kopieren + persistiertes Meeting-Protokoll in der App): Freigegebene Changes, anstehende Downtimes für Key-User/Produktion, offene bilaterale Klärungen und verschobene Punkte.

---

### 3.3 Perspektive C: Qualitätsmanagement & IT-Governance (Sicherheit, Transparenz & Audit)
*Ziel: Produktionssicherheit erhöhen, Störungsursachen schneller eingrenzen und Compliance-Nachweise (z. B. ISO 9001, ISO 27001, TISAX, NIS2) ohne Zusatzbürokratie liefern.*

1. **Lückenloser Audit-Trail:**
   * Unveränderliche Änderungshistorie pro Change: Erstellung, Bearbeitungen, Besprechung im Meeting XY, erteilte Auflagen/Freigaben sowie finaler Durchführungsstatus mit Zeitstempel und Benutzer/Team.
2. **Saubere Change-Klassifizierung:**
   * Unterscheidung in *Standard-Change* (geringes Risiko, Routine), *Normal-Change* (reguläre Vorstellung & Freigabe im Meeting) und *Emergency-Change / Hotfix* (sofortige Störungsbehebung ohne Vorab-Meeting -> erzwingt automatisch die Sichtbarkeit als Review-Punkt im darauffolgenden Meeting).
3. **Strukturierte Risiko-, Test- & Rollback-Abfrage:**
   * Klare Pflichtindikatoren bei relevanten Changes: Erwarteter Impact (*Kein Ausfall / Kurzunterbrechung / Wartungsfenster*), Teststatus (*Getestet auf Staging/Testsystem?*), Rollback-Fähigkeit (*Einfacher Rollback / Kein direkter Rollback möglich, z. B. DB-Schema*) sowie betroffene Standorte/Werke.
4. **Schlanker Systemkatalog mit Abhängigkeiten („Mini-CMDB“):**
   * Zentrale, aber bewusst leichtgewichtige Pflege der Systeme/Services inkl. verantwortlichem Team (**System Owner**), Kritikalitätsstufe, Standorten, URL-Mustern und gerichteten Abhängigkeiten (*System A nutzt / beeinflusst System B*).
5. **Change-Freeze- & Sperrzeiten-Verwaltung:**
   * Pflege unternehmensweiter oder standortbezogener Sperrfenster (z. B. Monats-/Jahresabschluss, Inventur, Produktions-Anlaufphasen, Kern-Schichtzeiten). Changes innerhalb dieser Fenster werden deutlich als Regelverstoß/Sonderfall markiert und erfordern eine explizite Ausnahmebegründung.
6. **Ergebniskontrolle & „72-Stunden-Störungs-Rückschau“ (Incident-Analyse):**
   * Dedizierte Schnellansicht für den Störungsfall (z. B. Produktionsstillstand am Montagmorgen): *„Welche Changes wurden in den letzten 24 / 72 / 168 Stunden an System X oder seinen verbundenen Nachbarsystemen durchgeführt?“* – inklusive Möglichkeit, nachträglich zu markieren, falls ein Change einen Incident ausgelöst hat.
7. **Kennzahlen (KPIs) & Audit-Export:**
   * Auswertungen auf Knopfdruck: Anzahl Changes pro Zeitraum/System/Team, *Change Failure Rate* (Rollbacks / ausgelöste Störungen), Quote ungeplanter Emergency-Changes, Einhaltung der Vorlaufzeiten (Lead Time bis zur Umsetzung) sowie sauberer CSV-/PDF-Export für interne und externe Audits.

---

## 4. Zentrale Domänen-Entitäten (Ausgangspunkt für das Datenmodell)

Für die anschließende technische Planung zeichnen sich folgende Kernobjekte ab:

* **Team:** Name, Kürzel, Farbe, Stammsysteme, typische Ansprechpartner.
* **System (Service / Applikation):** Name, Kurzbeschreibung, Kritikalität, verantwortliches Owner-Team, betroffene Werke/Standorte, URL-Erkennungsmuster (für PRs/Tickets), Abhängigkeiten zu anderen Systemen.
* **Standort / Werk (optional konfigurierbar):** z. B. Werk 1, Werk 2, Zentrale, Global – wichtig für produzierende Unternehmen mit mehreren Produktionsstätten.
* **Change:** Titel, Kurzbeschreibung („Warum & Was“), einreichendes Team, betroffene Systeme (primär + ggf. sekundär), Kategorie (*Standard / Normal / Emergency*), Zeitfenster (Start/Ende), erwarteter Impact/Downtime, Test- & Rollback-Indikatoren, externe Referenz-Links (PR, Ticket, Doku), Lifecycle-Status (*Draft -> Scheduled/In Review -> Needs Clarification -> Approved -> Completed / Rolled Back / Canceled*), Audit-Log.
* **Series / Template:** Vorlagen und wiederkehrende Change-Serien pro Team.
* **Meeting (CAB-Session):** Datum, Status, verknüpfte/besprochene Changes, Meeting-Entscheidungen/Auflagen, Anwesenheits-/Vollständigkeits-Check der Teams, generiertes Ergebnisprotokoll.
* **FreezeWindow (Sperrzeit):** Zeitraum, Titel/Grund (z. B. *Jahresinventur*), Geltungsbereich (alle Systeme vs. bestimmte Systeme/Werke), Schweregrad (*Warnung* vs. *Hartes Freeze*).

---

## 5. Offene Leitfragen für die nächsten Planungsschritte

In den kommenden Ausbaustufen dieses Projekts sollten folgende Aspekte aus verschiedenen Blickwinkeln (UX, Architektur, Security, MVP-Schnitt) detailliert geplant werden:

1. **MVP-Schnitt (v0.1 vs. v1.0):** Welche Features gehören zwingend in die allererste nutzbare Version, um Excel sofort abzulösen, und was folgt modular in Iteration 2 und 3?
2. **Authentifizierung & Rollenmodell im Self-Hosting:**
   * Wie halten wir den Einstieg minimal (z. B. lokaler Login + vertrauensbasiertes Team-Prinzip wie im Wiki), bieten aber für 100-Mann-Abteilungen sauberes SSO (OIDC / Keycloak / Entra ID oder Reverse-Proxy-Header wie `Remote-User`) und revisionssichere User-Zuordnung für den Audit-Trail?
3. **Tech-Stack & Deployment-Architektur:**
   * Welcher Stack bietet die beste Balance aus hoher Entwicklungsgeschwindigkeit, reaktiver Tastatur-First-UI (speziell für Schnelleingabe & Live-Moderationsmodus), minimalem RAM/CPU-Footprint im Docker-Container (z. B. SQLite out-of-the-box + optional Postgres) und hoher Attraktivität für Open-Source-Contributoren?
4. **Echtzeit-Verhalten im Meeting:**
   * Sollen Team-Vertreter das Meeting nur über den Screenshare des Moderators verfolgen, oder können alle parallel im eigenen Browser einen synchronisierten „Live-Mitlese-Modus“ öffnen (z. B. um live das *„Redebedarf ✋“*-Flag zu drücken)?
5. **UI/UX-Konzept der 3 Kernansichten:**
   * *Alltags-/Team-Ansicht* (Schnelleingabe, Entwürfe, Rückmeldungs-Banner, Kalender/Liste)
   * *Moderations-/Spotlight-Ansicht* (Beamer-/Screenshare-Fokus)
   * *QM-/Analyse-Ansicht* (72h-Rückschau, System-Abhängigkeiten, Freeze-Kalender, Audit-Export)
