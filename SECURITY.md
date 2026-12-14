# Security Policy

## Supported Versions

SlimCAB is maintained on the `main` branch targeting .NET 10 LTS. Security fixes are applied directly to the latest release and `main`.

## Reporting a Vulnerability

Please **do not** report security vulnerabilities through public GitHub issues.

Instead, report vulnerabilities privately to the repository maintainers (for example via GitHub Security Advisories / private vulnerability reporting on the repository) with:
- A clear description of the issue and affected component or endpoint
- Steps to reproduce or a minimal proof of concept
- Potential impact assessment (authentication bypass, privilege escalation, injection, etc.)

We aim to acknowledge reports within 3 business days and coordinate a fix before public disclosure.

## Hardening Baseline for Production

Before exposing SlimCAB inside a company network or TISAX/ISO 27001 scope, review [docs/09-tisax-compliance-and-hardening.md](docs/09-tisax-compliance-and-hardening.md). In particular:
- Prefer `Auth:Mode = Oidc` with MFA enforced by your Identity Provider.
- Run behind a TLS-terminating reverse proxy with `Security:RequireSecureCookies = true` and an explicit `AllowedHosts` value.
- Keep `Feeds:AllowAnonymous = false` and supply secrets via `*_FILE` environment variables.
