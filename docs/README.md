# SlimCAB Documentation Index

This directory contains the functional specifications, architecture design, UI/UX standards, compliance mapping, and permission documentation for **SlimCAB** (*IT Change Tracking, CAB Meeting Coordination & Incident Lookup*), derived from [PROJECT.md](../PROJECT.md).

---

## Document Overview

| Document | Audience | Scope & Focus |
| :--- | :--- | :--- |
| [01-perspective-qm-governance.md](01-perspective-qm-governance.md) | Quality management, IT governance, leadership | Audit trail, classification, system catalog, freeze windows, management reporting (KPIs, CSV/PDF) |
| [02-perspective-dev-teams.md](02-perspective-dev-teams.md) | Software engineering teams, IT operations | Quick entry (< 30 seconds), generic reference links, team drafts, conflict detection, `.ics` feeds |
| [03-perspective-cab-moderator.md](03-perspective-cab-moderator.md) | CAB meeting moderators | Spotlight mode, keyboard shortcuts, 4-section agenda, parking lot, timeboxing, live sync, minutes |
| [04-perspective-incident-lookup.md](04-perspective-incident-lookup.md) | Operations & incident responders | `Incident Lookup`, 24h/72h/7d lookback, 1–2 hop dependency search, incident attribution |
| [05-technical-architecture.md](05-technical-architecture.md) | Software architects, DevOps, developers | `.NET 10`, Blazor `InteractiveServer`, EF Core (SQLite & PostgreSQL), generic OIDC, data model, Docker |
| [06-ui-ux-design.md](06-ui-ux-design.md) | UI/UX designers, frontend contributors | Dark MudBlazor palette, Google Material Icons, English wording, navigation & layout blueprints |
| [07-development-and-agent-guidelines.md](07-development-and-agent-guidelines.md) | Contributors & coding agents | Coding, architecture, UI, wording, and unit-test standards (`DRY`, `KISS`, `SOLID`) |
| [08-implementation-roadmap.md](08-implementation-roadmap.md) | Maintainers & contributors | 6-phase implementation plan, deliverables, acceptance criteria, technical risks |
| [09-tisax-compliance-and-hardening.md](09-tisax-compliance-and-hardening.md) | Information security (ISO/TISAX), ops, auditors | VDA ISA 6.0 control mapping, production hardening (OIDC, TLS, secrets), backup & retention |
| [10-roles-and-permissions.md](10-roles-and-permissions.md) | Administrators, QM, security officers | Role hierarchy (`Viewer`, `TeamMember`, `Moderator`, `Admin`), permission matrix, OIDC group mapping |
| [11-gdpr-privacy-and-compliance.md](11-gdpr-privacy-and-compliance.md) | Data Protection Officer (DPO), Works Council, legal | Personal data inventory, cookies/storage, outbound network matrix, GDPR anonymization, auth-log retention, TOMs, BetrVG notes |

---

## Mandatory Guardrails (Summary)

1. **Offline-by-default / opt-in integrations:** Zero outbound API calls unless an administrator explicitly configures a read-only external change source integration (`Settings -> External Integrations`). External items can always be linked as plain URLs (`Reference Link`) with local pattern matching, or pushed in via the hashed-API-key inbound endpoint (`POST /api/integrations/ingest`).
2. **Entry under 30 seconds:** Routine changes must require minimal fields and stay faster to maintain than a spreadsheet.
3. **English-only UI and code:** Every UI label, status badge, report export, identifier, comment, test, and commit message is written strictly in English.
4. **Dark MudBlazor UI & Material Icons:** Use MudBlazor dark theme tokens and Google Material Icons exclusively — zero emojis, zero custom SVGs, and no AI clichés.
5. **Generic authentication:** Standard OpenID Connect (`OIDC`) without vendor-specific code, paired with optional hardened local cookie authentication.
6. **Database flexibility:** SQLite out of the box in a single container, with optional PostgreSQL support via Entity Framework Core.
7. **Modular architecture:** Clean inward dependencies following `DRY`, `KISS`, and `SOLID` with pragmatic xUnit tests on domain rules and exports.
