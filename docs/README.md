# SlimCAB – Planungs- und Architekturdokumentation

Dieses Verzeichnis enthält die vollständige fachliche, gestalterische und technische Planung für **SlimCAB** (*Lightweight IT Change Coordination & CAB Meeting App*) auf Basis von [PROJECT.md](../PROJECT.md).

---

## Dokumentübersicht

| Dokument | Zielgruppe | Inhalt & Schwerpunkt |
| :--- | :--- | :--- |
| [01-perspektive-qm-governance.md](01-perspektive-qm-governance.md) | Qualitätsmanagement, IT-Governance, Management | Audit-Trail, Klassifizierung, Systemkatalog, Sperrzeiten, **Reporting nach oben (KPIs, CSV/PDF)** |
| [02-perspektive-dev-teams.md](02-perspektive-dev-teams.md) | Software-Entwicklungsteams, IT-Betrieb | Schnelleingabe (< 30 Sekunden), generische Referenz-Links, Team-Entwürfe, Kollisionswarnung, `.ics`-Feeds |
| [03-perspektive-cab-moderator.md](03-perspektive-cab-moderator.md) | CAB-Meeting-Moderation | Spotlight-Modus, Tastatursteuerung, Smart Agenda, Parkplatz, Timeboxing, Live-Sync, Protokoll |
| [04-perspektive-fail-case.md](04-perspektive-fail-case.md) | Störungsanalyse / Incident Response | `Incident Lookup`, 24h/72h/7d-Rückschau, Abhängigkeits-Suche (1–2 Hops), Störungszuordnung |
| [05-technische-architektur.md](05-technische-architektur.md) | Software-Architekten, DevOps, Entwickler | .NET 10, Blazor InteractiveServer, EF Core (SQLite & PostgreSQL), generisches OIDC, Datenmodell, Docker |
| [06-ui-ux-konzept.md](06-ui-ux-konzept.md) | UI/UX-Design, Frontend-Entwicklung | Dunkles MudBlazor-Designsystem, Google Material Icons, englisches Wording, Ansichts-Blueprints |
| [07-entwicklungs-und-agent-richtlinien.md](07-entwicklungs-und-agent-richtlinien.md) | Entwickler & KI-Coding-Agents | Verbindliche Coding-, Architektur-, UI-, Wording- und Unit-Test-Richtlinien (DRY, KISS, SOLID) |
| [08-umsetzungsplan-roadmap.md](08-umsetzungsplan-roadmap.md) | Projektsteuerung, Entwicklungsteams | Phasenplan (Phase 1–6), Arbeitspakete, Akzeptanzkriterien, technische Risiken & Gegenmaßnahmen |
| [09-tisax-compliance-und-hardening.md](09-tisax-compliance-und-hardening.md) | Informationssicherheit (ISO/TISAX), Betrieb, Auditoren | VDA ISA 6.0 Control-Mapping, Hardening-Leitfaden (OIDC, TLS, Secrets), Backup & DSGVO |
| [10-rollen-und-berechtigungen.md](10-rollen-und-berechtigungen.md) | Administratoren, QM, Sicherheitsbeauftragte | Rollenhierarchie (`Viewer`, `TeamMember`, `Moderator`, `Admin`), Rechtematrix & OIDC-Gruppenmapping |

---

## Verbindliche Leitplanken (Kurzfassung)

1. **Zero-Integration:** Keine ausgehenden API-Verbindungen zu Ticket-, Git-, Chat- oder Mail-Systemen. Alle Verweise erfolgen über generische URL-Referenzen (`Reference Link`) und lokale Mustererkennung.
2. **Eingabe unter 30 Sekunden:** Routine-Changes müssen für Entwicklungsteams minimalinvasiv und schneller als eine Tabellenkalkulation erfassbar sein.
3. **Strikte UI- und Code-Sprache:** Die gesamte Benutzeroberfläche (inklusive Labels, Statusnamen, Meldungen und Exporte) sowie der gesamte Quellcode (inklusive Kommentare, Tests und Commit-Messages) sind **ausschließlich auf Englisch**.
4. **Dunkles, ruhiges Design mit MudBlazor:** Professionelles Dark Theme, ausschließlich **Google Material Icons** aus MudBlazor, keinerlei Emojis, keine generischen KI-Floskeln und klare, nicht-technische Sprache in der UI.
5. **Generische Authentifizierung:** Standard-basiertes OpenID Connect (OIDC) ohne herstellerspezifischen Code sowie ein optionaler lokaler Login für kleine Installationen.
6. **Datenbank-Flexibilität:** Out-of-the-box mit **SQLite** im Single-Container-Betrieb; optional nahtloser Betrieb mit **PostgreSQL** über Entity Framework Core.
7. **Saubere Architektur:** Modulares Projekt-Layout nach **DRY**, **KISS** und **SOLID** mit pragmatischen Unit-Tests auf der Domänen- und Exportlogik.
