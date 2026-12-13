# TISAX-Compliance (VDA ISA 6.0) & Self-Hosting Hardening Guide

> **Ziel:** Dieses Dokument beschreibt, wie kleine und mittlere Unternehmen (KMU) sowie interne IT-Abteilungen **SlimCAB** im Self-Hosting so betreiben und konfigurieren, dass alle relevanten Anforderungen von **TISAX (VDA ISA 6.0, Assessment Level AL2 & AL3)** und **ISO/IEC 27001** sauber erfüllt und im Audit nachgewiesen werden können.

---

## 1. Einordnung im TISAX-Audit

Eine einzelne Software erhält kein eigenständiges TISAX-Label – zertifiziert wird stets das **Informationssicherheits-Managementsystem (ISMS)** und der **reale Betrieb** am Standort. Entscheidend für das Audit ist, dass ein eingesetztes IT-Governance-Werkzeug:
1. keine eigenen Sicherheitsbefunde verursacht (keine Standardpasswörter, keine offenen anonymen Endpunkte, sauberer Schutz vor Brute-Force und Session-Missbrauch),
2. revisionssichere Nachweise für **Change Management (`ISA 5.2.6`)** und **Logging (`ISA 5.2.5`)** liefert,
3. sich nahtlos in bestehende **Identitäts- (OIDC + MFA)**, **SIEM-** und **Backup-Prozesse** einfügt.

---

## 2. VDA ISA 6.0 Control-Mapping

| VDA ISA 6.0 Control | Anforderung (Kurzfassung) | Technische Umsetzung in SlimCAB | Nachweis für den Auditor |
| :--- | :--- | :--- | :--- |
| **ISA 1.3.4 / 4.1.1** | Need-to-Know & Zugriffsschutz auf interne Systeminformationen | `Feeds:AllowAnonymous = false` (Secure-by-Default); Zugriff auf UI, APIs und Feeds nur authentifiziert oder per hoch-entropischem `ReadOnlyToken`. | `appsettings.json` / Env-Konfig + `Settings -> Security` Posture-Ansicht. |
| **ISA 4.1.2** | Sichere Authentifizierung, Passwortkomplexität, Brute-Force-Schutz, Session-Management | Generisches OIDC (empfohlen inkl. MFA); bei lokalem Login: zufälliges Bootstrap-Passwort mit Wechselzwang (`MustChangePassword`), Passwort-Policy (>= 12 Zeichen, Komplexität), Rate-Limiting (`10 req/min/IP`), Account-Lockout (`5` Fehlversuche -> `15 Min`), `SecurityStamp`-Validierung, konfigurierbares Session-Timeout (`60 Min`). | `Settings -> Security`, `AuditEvent`-Log (`LoginFailed`, `AccountLockedOut`, `PasswordChanged`). |
| **ISA 4.1.3** | Zeitnahe Entziehung von Zugriffsrechten (Offboarding / Rollenwechsel) | Zentrales Offboarding über OIDC-IdP; bei lokalen Konten sofortige Session-Invalidierung durch `SecurityStamp`-Rotation bei Deaktivierung oder Rollenänderung. | `AuditEvent` (`UserUpdated`, `RoleChanged`) + OIDC-Konfiguration. |
| **ISA 5.2.1 / 5.3.1** | Schwachstellen- & Patch-Management | `SECURITY.md`, gepinnte Runtime-Container (`dotnet/aspnet:10.0`), keine Drittanbieter-CDNs, NuGet-Prüfung ohne bekannte CVEs (`dotnet list package --vulnerable`). | [SECURITY.md](../SECURITY.md), CI/Release-Checkliste. |
| **ISA 5.2.2 / 5.2.4** | Transportverschlüsselung, Härtung & Secrets-Management | `ForwardedHeaders` für TLS-terminierende Reverse Proxies, `HSTS`, `RequireSecureCookies = true`, Security-Header (`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`), persistente Data-Protection-Keys (`/data/keys`), `*_FILE` Docker-Secrets. | Reverse-Proxy-Config, `docker-compose`, `Settings -> Security`. |
| **ISA 5.2.5** | Protokollierung sicherheitsrelevanter Ereignisse | Append-only `AuditEvent`-Tabelle + strukturierte JSON-Logs auf `stdout` für SIEM/Log-Archivierung (Logins, Fehlversuche, Lockouts, Passwortwechsel, Rollenänderungen, Report-Exporte, Change-Freigaben). | `Settings -> Security` (Audit-Log) & SIEM-Weiterleitung. |
| **ISA 5.2.6** | Gelenktes Change Management & Funktionstrennung (Segregation of Duties) | Kategorisierung (`Standard` / `Normal` / `Emergency`), Freeze-Fenster mit Ausnahmepflicht, CAB-Protokolle, optional erzwingbares **Vier-Augen-Prinzip** (`Security:EnforceFourEyesPrinciple = true`). | `Reports & Audit` (PDF/CSV), Change-Historie, CAB-Protokolle. |
| **ISA 5.2.7** | Datensicherung & Wiederanlauf | Konsistente Online-Backups via `sqlite3 .backup` bzw. `pg_dump`; getrennte Datenvolumes (`/data`). | Backup-Skripte & dokumentierter Restore-Test. |

---

## 3. Verbindlicher Hardening-Leitfaden für Produktivbetrieb (AL2 / AL3)

### 3.1 Authentifizierung: OIDC + MFA bevorzugen
Für den produktiven KMU-Einsatz sollte SlimCAB im Modus `Auth:Mode = "Oidc"` (oder `"Hybrid"` mit starkem Notfall-Admin) betrieben werden:
* Aktivieren Sie **Multi-Faktor-Authentifizierung (MFA)** im unternehmensweiten Identity Provider.
* Mappen Sie Berechtigungen über `Auth:Oidc:GroupToRoleMapping` auf `Viewer`, `TeamMember`, `Moderator` und `Admin`.
* Wenn `Auth:Mode = "Local"` genutzt wird:
  * Setzen Sie `Auth:BootstrapAdmin:Password` beim Erststart **nicht** hart in eingecheckte Dateien; lassen Sie entweder ein zufälliges Einmalpasswort im Startup-Log erzeugen (Wechselzwang beim ersten Login aktiv) oder übergeben Sie es per Docker-Secret (`Auth__BootstrapAdmin__Password_FILE`).

### 3.2 Reverse Proxy, TLS & Cookies
SlimCAB terminiert kein eigenes TLS im Container, sondern wird hinter einem internen Reverse Proxy (z. B. Nginx, Caddy, Traefik oder HAProxy) betrieben:
* Erzwingen Sie mindestens **TLS 1.2 / TLS 1.3** am Reverse Proxy.
* Setzen Sie folgende Umgebungsvariablen im Produktiv-Container:
  ```env
  Security__RequireSecureCookies=true
  Security__SessionTimeoutMinutes=60
  Security__EnforceFourEyesPrinciple=true
  Security__DataProtectionKeysPath=/data/keys
  AllowedHosts=cab.internal.example.com
  ```
* `UseForwardedHeaders()` verarbeitet `X-Forwarded-For` und `X-Forwarded-Proto` für korrektes Rate-Limiting und sichere OIDC-Redirects.

### 3.3 Docker Secrets (`*_FILE`) statt Klartext-Passwörter
Für sensible Werte unterstützt SlimCAB beim Start automatisch das Suffix `_FILE` (Standard-Konvention für Docker/Orchestrator-Secrets):
* `Database__ConnectionString_FILE=/run/secrets/db_conn`
* `Auth__Oidc__ClientSecret_FILE=/run/secrets/oidc_secret`
* `Auth__BootstrapAdmin__Password_FILE=/run/secrets/admin_password`
* `Feeds__ReadOnlyToken_FILE=/run/secrets/feed_token`

### 3.4 Feeds & Network Exposure
* Im Standard ist `Feeds:AllowAnonymous = false`. Lassen Sie dies im TISAX-Umfeld aktiv.
* Falls Kalender-Clients `.ics`-Feeds abonnieren sollen, erzeugen Sie einen zufälligen Token (`openssl rand -hex 32`) und übergeben ihn über `Feeds__ReadOnlyToken` bzw. `Feeds__ReadOnlyToken_FILE`.
* **Keine Demodaten in Produktion:** Starten Sie produktive Instanzen niemals mit `--seed-sample-data` oder `Seed__SampleData=true`.

---

## 4. Backup-, Restore- & Aufbewahrungskonzept

### 4.1 Konsistentes Backup
* **SQLite (mit aktivem WAL-Mode):** Kopieren Sie niemals nur die `.db`-Datei während des Betriebs per `cp`. Nutzen Sie den konsistenten Online-Backup-Befehl:
  ```bash
  sqlite3 /data/slimcab.db ".backup '/backups/slimcab-$(date +%F).db'"
  ```
* **PostgreSQL:**
  ```bash
  pg_dump -Fc -h db -U slimcab slimcab > /backups/slimcab-$(date +%F).dump
  ```
* Sichern Sie zusätzlich `/data/keys` (Data-Protection-Keys), damit nach einem Restore aktive Cookie-Sessions nicht korrupt werden.

### 4.2 Aufbewahrung & DSGVO-Abgrenzung
* `AuditEvent`-Einträge speichern den Anzeigenamen (`ActorDisplayName`) und Teamnamen als unveränderlichen Zeitstempel-Snapshot für die Nachweispflicht (`ISA 5.2.6`).
* Im Rahmen von IT-Governance-/Change-Nachweisen stützt sich die Verarbeitung auf berechtigtes Interesse / rechtliche Compliance-Nachweispflichten (Art. 6 Abs. 1 lit. c/f DSGVO). Legen Sie im Verzeichnis von Verarbeitungstätigkeiten (VVT) eine klare Aufbewahrungsfrist (z. B. 3–7 Jahre analog zu Auditzyklen) fest.
