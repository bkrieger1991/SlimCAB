# Contributing to SlimCAB

Thank you for your interest in contributing to SlimCAB. This guide outlines how to set up the project locally and the architectural standards we follow.

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (the exact version is pinned in `global.json`)
- Git
- Optional: Docker & Docker Compose for container testing

---

## Local Setup & Verification

1. Clone the repository and restore dependencies:
   ```bash
   dotnet restore SlimCAB.slnx
   ```
2. Run all unit and integration tests:
   ```bash
   dotnet test SlimCAB.slnx
   ```
3. Run the web app locally with SQLite:
   ```bash
   dotnet run --project src/SlimCAB.Web/SlimCAB.Web.csproj -- --seed-sample-data
   ```

---

## Architecture & Coding Guidelines

All contributors must adhere to the project's architectural guardrails (see [docs/07-entwicklungs-und-agent-richtlinien.md](docs/07-entwicklungs-und-agent-richtlinien.md) for the full specification):

1. **Zero-Integration Guarantee:** Do not add outbound HTTP/API clients to external ticket, Git, or chat systems, and do not add third-party CDN dependencies.
2. **Vendor Neutrality:** Keep UI labels and authentication provider handling strictly generic (`Reference Link`, standard OpenID Connect).
3. **English-Only Code and UI:** All identifiers, comments, XML docs, tests, commit messages, and UI strings must be written in English.
4. **UI & Design Consistency:**
   - Use **MudBlazor** components and the centralized dark theme tokens (`SlimCabTheme`).
   - Use **Google Material Icons** (`Icons.Material.Outlined.*` / `Filled.*`) exclusively — do not add custom SVG icons or emojis.
   - Keep UI wording concise, neutral, and easy to understand for non-technical users.
5. **Blazor InteractiveServer & EF Core:**
   - Always use `IAppDbContextFactory` / `IDbContextFactory<AppDbContext>` for short-lived database contexts. Never inject `AppDbContext` directly into `.razor` components.
   - Maintain compatibility with **both SQLite and PostgreSQL**. Whenever you change domain entities or EF configurations, generate updated migrations for both `SqliteAppDbContext` and `PostgreSqlAppDbContext`.
6. **Pragmatic Testing:**
   - Write focused xUnit tests for domain rules, state transitions, conflict/dependency logic, KPI calculations, security policies, and exports.
   - Avoid brittle UI snapshot tests or trivial DTO property tests.

---

## Pull Request Process

1. Create a focused feature or fix branch from `main`.
2. Keep commits clean and descriptive (e.g., `feat(changes): ...`, `fix(auth): ...`, `docs: ...`).
3. Confirm `dotnet build SlimCAB.slnx` produces zero warnings and `dotnet test SlimCAB.slnx` passes.
4. Open a pull request describing the motivation, changes, and verification steps.
