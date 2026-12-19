# Third-Party Notices & Open-Source License Audit

SlimCAB itself is licensed under the **MIT License** (see [LICENSE](LICENSE)).

This document lists the third-party runtime, NuGet, and container packages bundled with or used to build and test SlimCAB, based on resolved package metadata (`dotnet list SlimCAB.slnx package --include-transitive`).

> **License Compliance Summary:** All production, runtime, and test dependencies use **permissive open-source licenses** (`MIT`, `Apache-2.0`, `PostgreSQL`, `curl`/`MIT-like`, `Bitstream Vera`/`DejaVu`, `Public Domain`). **No GPL, LGPL, or AGPL copyleft packages** are linked into SlimCAB.

---

## 1. Production Application Dependencies (.NET / NuGet)

| Package | Resolved Version | License | Role |
| :--- | :--- | :--- | :--- |
| `Microsoft.AspNetCore.Authentication.OpenIdConnect` | `10.0.16` | MIT | Standard OIDC (`Authorization Code + PKCE`) authentication |
| `Microsoft.Bcl.Cryptography` | `11.0.1` | MIT | Cryptographic primitives |
| `Microsoft.Data.Sqlite.Core` | `10.0.16` | MIT | SQLite ADO.NET provider |
| `Microsoft.EntityFrameworkCore` | `10.0.16` | MIT | ORM core |
| `Microsoft.EntityFrameworkCore.Abstractions` | `10.0.16` | MIT | EF Core abstractions |
| `Microsoft.EntityFrameworkCore.Design` | `10.0.16` | MIT | Build/migration tooling (`PrivateAssets=all`, not shipped at runtime) |
| `Microsoft.EntityFrameworkCore.Relational` | `10.0.16` | MIT | EF Core relational layer |
| `Microsoft.EntityFrameworkCore.Sqlite` | `10.0.16` | MIT | EF Core SQLite provider |
| `Microsoft.EntityFrameworkCore.Sqlite.Core` | `10.0.16` | MIT | EF Core SQLite core |
| `Microsoft.Extensions.*` (Caching, DI, Logging, Options, Primitives, etc.) | `10.0.16` | MIT | .NET host & infrastructure extensions |
| `Microsoft.IdentityModel.*` (`Abstractions`, `JsonWebTokens`, `Logging`, `Protocols`, `Protocols.OpenIdConnect`, `Tokens`) | `8.19.2` | MIT | JWT / OIDC protocol handling |
| `System.IdentityModel.Tokens.Jwt` | `8.19.2` | MIT | JWT token parsing & validation |
| `MudBlazor` | `9.15.0` | MIT | Blazor UI component library (local CSS/JS/icons; zero external CDNs) |
| `Npgsql` | `10.0.4` | PostgreSQL | PostgreSQL ADO.NET driver |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | `10.0.4` | PostgreSQL | EF Core PostgreSQL provider |
| `PDFsharp` | `6.1.1` | MIT | Cross-platform PDF report generation (replaces copyleft/commercial PDF libs) |
| `SQLitePCLRaw.bundle_e_sqlite3` / `core` / `lib.e_sqlite3` / `provider.e_sqlite3` | `2.1.14` | Apache-2.0 | Bundled SQLite native bindings (SQLite engine itself is Public Domain) |
| `Humanizer.Core` | `2.14.1` | MIT | Transitive dependency of EF Core Design (`PrivateAssets=all`) |

## 2. Container Runtime Components (`Dockerfile`)

| Component | License | Purpose |
| :--- | :--- | :--- |
| `mcr.microsoft.com/dotnet/aspnet:10.0` (Debian + .NET 10 runtime) | MIT (.NET runtime) + Debian DFSG-compliant OS base packages | Application runtime image |
| `fonts-dejavu-core` | Bitstream Vera / DejaVu License (permissive) | TrueType fonts for cross-platform PDFsharp rendering |
| `curl` | curl License (MIT-like, permissive) | Local container `/health` probe in Docker Compose |

## 3. Test-Only Dependencies (`tests/SlimCAB.Tests`, Not Shipped in Production Image)

| Package | Resolved Version | License |
| :--- | :--- | :--- |
| `Microsoft.AspNetCore.Mvc.Testing` | `10.0.16` | MIT |
| `Microsoft.Extensions.Validation` | `10.0.16` | MIT |
| `Microsoft.NET.Test.Sdk` | `18.13.0` | MIT |
| `coverlet.collector` | `10.1.1` | MIT |
| `xunit` / `xunit.assert` / `xunit.core` / `xunit.extensibility.*` | `2.9.3` | Apache-2.0 |
| `xunit.runner.visualstudio` | `4.0.2` | Apache-2.0 |

## 4. Automated SBOM & Vulnerability Verification

Every CI build generates an SPDX Software Bill of Materials (`slimcab.spdx.json` artifact via Anchore Syft/sbom-action) and runs:
- **NuGet Audit Build Gate** (`Directory.Build.props`): `NuGetAuditMode=all`, failing compilation on `NU1902` (Moderate), `NU1903` (High), and `NU1904` (Critical).
- **Trivy Container Gate** (`.github/workflows/ci-docker.yml`): fails CI on fixable `CRITICAL` or `HIGH` OS or library CVEs, scanning the exact Docker image pushed to GHCR.
