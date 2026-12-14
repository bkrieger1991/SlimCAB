# Rollen, Gruppen und Berechtigungen

Dieses Dokument beschreibt das Berechtigungsmodell von **SlimCAB**, die Vererbungshierarchie der Anwendungsrollen (`UserRole`), die genaue Funktionsmatrix im Code sowie das Mapping externer Gruppen über OpenID Connect (OIDC).

---

## 1. Trennung zwischen Rollen (`UserRole`) und Teams (`Team`)

SlimCAB trennt strikt zwischen **Berechtigungen** (was ein Benutzer tun darf) und **organisatorischer Zugehörigkeit** (zu welchem Team er gehört):

* **Rolle (`UserRole`):** Steuert die Autorisierung in UI, Blazor-Komponenten und HTTP-Endpunkten über ASP.NET-Core-Policies (`AuthPolicies`). Jeder Benutzer besitzt genau eine Rolle.
* **Team (`Team`):** Repräsentiert ein Fach- oder Entwicklungsteam (z. B. *ERP & Finance*, *MES Production*, *Infrastructure*). Die Teamzuordnung hat **keine Berechtigungsfunktion**, sondern dient der Koordination:
  * Vorauswahl des `Submitting Team` im Dialog *New Change*
  * Optionale Filterung im Tab *Team Drafts* (`My Team Only`)
  * Anzeige überfälliger Team-Changes im `PendingFeedbackBanner`
  * Anwesenheits- und Statusabgleich im CAB-Meeting (`Confirmed: No Changes`)

---

## 2. Rollenübersicht und Vererbungshierarchie

Die Rollen sind in `SlimCAB.Domain.Enums.UserRole` als aufsteigende Hierarchie definiert. Die zugehörigen ASP.NET-Core-Policies in `SlimCAB.Infrastructure.Auth.AuthPolicies` schließen jeweils alle höheren Rollen automatisch ein:

| Rolle | Enum-Wert | Policy (`AuthPolicies`) | Eingeschlossene Rollen | Typische Zielgruppe |
| :--- | :---: | :--- | :--- | :--- |
| `Viewer` | `0` | `Viewer` | `Viewer`, `TeamMember`, `Moderator`, `Admin` | Auditoren, QM, Management, lesende Stakeholder |
| `TeamMember` | `1` | `TeamMember` | `TeamMember`, `Moderator`, `Admin` | Softwareentwickler, Betriebs- und Systemteams |
| `Moderator` | `2` | `Moderator` | `Moderator`, `Admin` | CAB-Moderation, Change Management |
| `Admin` | `3` | `Admin` | `Admin` | Plattform- und Systemadministratoren |

> **Grundsatz:** Eine höhere Rolle erbt immer alle Rechte der darunterliegenden Rollen. Alle Seiten der Webanwendung (mit Ausnahme von `/auth/login`, `/auth/access-denied`, `/auth/oidc-login`, `/auth/logout`, `/health`, `/Error` sowie explizit anonym freigegebenen Feeds) erfordern mindestens eine gültige Anmeldung (`Viewer`).

---

## 3. Detaillierte Berechtigungsmatrix

Die folgende Matrix bildet den tatsächlichen Stand der Autorisierungsprüfungen in `SlimCAB.Web` und `SlimCAB.Application` ab:

### 3.1 Changes, Entwürfe & Serien (`/`, `/changes/{Id}`)

| Aktion / Ansicht | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| *Upcoming*, *Team Drafts*, *Calendar*, *Action Required* lesen | Ja | Ja | Ja | Ja |
| Change-Details, Konflikte und `Audit History` einsehen | Ja | Ja | Ja | Ja |
| Change anlegen (`New Change`), als Draft speichern, planen & bearbeiten | Nein | Ja | Ja | Ja |
| Change duplizieren (`Duplicate`) | Nein | Ja | Ja | Ja |
| `Discussion Requested` umschalten | Nein | Ja | Ja | Ja |
| Rückmeldung erfassen (`Completed`, `Rolled Back`, `Reschedule`) | Nein | Ja | Ja | Ja |
| Wiederkehrende Serien (`Recurring Series`) anlegen, Drafts generieren, überspringen, archivieren | Nein | Ja | Ja | Ja |

### 3.2 CAB-Meeting (`/cab-meeting`)

| Aktion / Ansicht | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| Live-Meeting mitverfolgen (Follow Mode) und vergangene Protokolle einsehen / kopieren | Ja | Ja | Ja | Ja |
| Im laufenden Meeting `Discussion Requested` bei einem Change setzen/entfernen | Nein | Ja | Ja | Ja |
| CAB-Meeting starten (`Start CAB Meeting`) und beenden (`Close CAB Meeting`) | Nein | Nein | Ja | Ja |
| Spotlight-Navigation steuern, Tastaturkürzel nutzen (`J`, `K`, `A`, `C`, `D`, `F`, `Space`), Timer pausieren | Nein | Nein | Ja | Ja |
| Entscheidungen treffen (`Approve`, `Park for Clarification`, `Defer`, `Reject`) & Auflagen/Notizen erfassen | Nein | Nein | Ja | Ja |
| Alle unmarkierten Standard-Changes per Klick freigeben (`Approve All Remaining`) | Nein | Nein | Ja | Ja |
| Team-Checkliste abhaken (`Confirm 0` / `Confirmed: No Changes`) | Nein | Nein | Ja | Ja |

> **Ausnahme Vier-Augen-Prinzip:** Wenn `Security:EnforceFourEyesPrinciple = true` gesetzt ist, dürfen auch `Moderator` und `Admin` keinen **selbst erstellten** Change der Kategorien `Normal` oder `Emergency` freigeben. Bei `Standard`-Changes greift diese Sperre nicht.

### 3.3 Incident Lookup (`/incident-lookup`)

| Aktion / Ansicht | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| Changes nach Zeitraum, System (inkl. 1–2 Hops Abhängigkeiten), Standort und Suchbegriff durchsuchen | Ja | Ja | Ja | Ja |
| Change als Störungsursache markieren (`Flag as Incident Cause`) | Nein | Ja | Ja | Ja |

### 3.4 Reports, Exporte & Feeds (`/reports`, `/api/*`, `/feeds/*`)

| Aktion / Endpunkt | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| KPI-Dashboard (`/reports`) einsehen und filtern | Ja | Ja | Ja | Ja |
| CSV-Report (`/api/reports/csv`), PDF-Report (`/api/reports/pdf`) und Einzel-Audit (`/api/changes/{id}/audit.csv`) herunterladen | Ja | Ja | Ja | Ja |
| Kalender-Feed (`/feeds/calendar.ics`) und JSON-Feed (`/feeds/changes.json`) abrufen | Siehe Hinweis | Siehe Hinweis | Siehe Hinweis | Siehe Hinweis |

> **Hinweis zu `/feeds/*`:** Mit der Standardkonfiguration `Feeds:AllowAnonymous = false` ist für den Feed-Abruf entweder eine angemeldete Benutzersitzung (beliebige Rolle) oder ein gültiger `token`-Query-Parameter (`Feeds:ReadOnlyToken`) erforderlich. Wird `Feeds:AllowAnonymous = true` gesetzt und kein `ReadOnlyToken` konfiguriert, sind die Feeds ohne Login abrufbar. Jeder Export über `/api/reports/*` und `/api/changes/*/audit.csv` schreibt einen `ReportExported`-Eintrag in das Audit-Log.

### 3.5 Systemkatalog (`/catalog`)

| Aktion / Ansicht | `Viewer` | `TeamMember` | `Moderator` | `Admin` |
| :--- | :---: | :---: | :---: | :---: |
| Systeme, Abhängigkeiten, URL-Match-Regeln, Freeze-Fenster und Standorte einsehen | Ja | Ja | Ja | Ja |
| Systeme, Abhängigkeiten, URL-Match-Regeln, Freeze-Fenster und Standorte anlegen, bearbeiten, archivieren oder löschen | Nein | Nein | Nein | Ja |

### 3.6 Administration (`/settings`)

Der gesamte Bereich `/settings` ist durch `[Authorize(Policy = AuthPolicies.Admin)]` ausschließlich für die Rolle `Admin` zugänglich:

* Teams anlegen und archivieren
* Lokale Benutzerkonten anlegen, aktivieren/deaktivieren sowie Rollen zuweisen
* Sicherheits-Audit-Log (`Security` Tab, letzte `AuditEvent`-Einträge) einsehen
* Konfigurierte Sicherheits- und Feed-Einstellungen sowie Feed-URLs einsehen/kopieren
* Beispieldatensatz generieren (`Sample Data`)

### 3.7 Eigenes Konto (`/auth/change-password`)

* Jede angemeldete Rolle mit einem lokalen Konto (`IsLocalAccount = true`) darf unter `/auth/change-password` ihr eigenes Passwort ändern.
* Für OIDC-Konten ist die lokale Passwortänderung deaktiviert (Passwortverwaltung erfolgt im Identity Provider).

---

## 4. Externe Gruppen und OIDC-Rollenmapping

Bei aktiver OIDC-Authentifizierung (`Auth:Mode` = `Oidc` oder `Hybrid`) liest SlimCAB bei jedem Login die Gruppen- bzw. Rollen-Claims aus dem ID-/Access-Token aus und ordnet sie per `Auth:Oidc:GroupToRoleMapping` einer `UserRole` zu:

```json
{
  "Auth": {
    "Mode": "Oidc",
    "Oidc": {
      "Authority": "https://sso.example.internal/realms/it",
      "ClientId": "slimcab",
      "ClientSecret": "",
      "RoleClaimType": "groups",
      "NameClaimType": "name",
      "DefaultRole": "TeamMember",
      "GroupToRoleMapping": {
        "cab-admins": "Admin",
        "cab-moderators": "Moderator",
        "engineering-teams": "TeamMember",
        "qm-audit-readonly": "Viewer"
      }
    }
  }
}
```

### Auswertungsregeln beim Login (`ResolveHighestRole`)

1. SlimCAB sucht im `ClaimsPrincipal` nach allen Claims mit dem Typ aus `Auth:Oidc:RoleClaimType` (Standardwert: `"groups"`).
2. Für jeden gefundenen Gruppen-/Rollennamen wird in `GroupToRoleMapping` (case-insensitive) nach einer passenden `UserRole` gesucht.
3. Ist ein Benutzer Mitglied in **mehreren** gemappten Gruppen, gewinnt automatisch die **höchste Rolle** (`Admin` > `Moderator` > `TeamMember` > `Viewer`).
4. Passt keine der Gruppen aus dem Token zu `GroupToRoleMapping`, erhält der Benutzer die konfigurierte `DefaultRole` (Standardwert: `TeamMember`; für restriktive Umgebungen empfiehlt sich `"Viewer"`).
5. Das Team-Feld (`TeamId`) wird nicht automatisch aus OIDC-Claims abgeleitet, sondern bei Bedarf durch einen `Admin` unter **Settings -> Users** zugeordnet.

---

## 5. Übergreifende Sicherheits- und Governance-Regeln

* **Unveränderliches Audit-Log:** Keine Rolle — auch nicht `Admin` — kann Einträge in der Tabelle `AuditEvents` bearbeiten oder löschen. Statuswechsel, Freigaben, Rollenänderungen, fehlgeschlagene Logins, Account-Lockouts und Report-Exporte werden ausschließlich angehängt (*append-only*) und zusätzlich strukturiert auf `stdout` ausgegeben.
* **Kein hartes Löschen von Changes oder Katalogobjekten:** Changes und Katalog-Entitäten werden über Status (`Canceled`) bzw. `IsActive = false` archiviert, sodass historische Referenzen in abgeschlossenen Audits erhalten bleiben.
* **Sofortige Session-Invalidierung (`SecurityStamp`):** Ändert ein `Admin` die Rolle eines Benutzers oder deaktiviert ein Konto, rotiert SlimCAB dessen `SecurityStamp`. Bestehende Cookie-Sitzungen des betroffenen Benutzers werden beim nächsten Request automatisch verworfen.
