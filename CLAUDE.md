# Otomasyon

Stock management for a business that supplies bearings, belts, chains, grease and seals. UI text is Turkish, code is English; domain terms and their code names are in `GLOSSARY.md`.

- Plan (approved): `docs/plan/envanter-mvp-plani.md` — read before designing a feature.
- T1, T2, CRM and the Windows desktop app are built (`.scratch/t1-excelin-yerine/`, `.scratch/t2-is-akislari/`, `.scratch/crm/`, `.scratch/masaustu/`). Current work: go-live, `.scratch/t1-excelin-yerine/issues/18-canliya-gecis.md`.

## Build and test

- `dotnet test` runs every test project on Microsoft.Testing.Platform (`global.json`). One project: `dotnet test --project <path>`; VSTest-style arguments fail.
- Integration tests target LocalDB (`(localdb)\MSSQLLocalDB`, SQL Server 2025), not Testcontainers.
- Package versions live only in `Directory.Packages.props`. Warnings fail the build.

## Conventions

- Modules reach each other only through `*.Contracts` (ADR 0001); `tests/Otomasyon.ArchitectureTests` enforces it, so extend those tests when you add a new kind of project.
- Pages and layouts go in `src/Web/Otomasyon.Web.Ui`, shared with the desktop app (`src/Desktop`); `Otomasyon.Web.Client` only hosts the router and the browser-specific adapters behind Web.Ui interfaces (e.g. the cookie `IAuthClient`); the typed API clients and the SignalR connection, which both hosts use, are in `Otomasyon.Web.Http`.
- Integration tests use `OtomasyonApiFactory`, which gives each test class its own LocalDB database; a bare `WebApplicationFactory<Program>` would write to the development database.
- The API host serves the Blazor client through `MapStaticAssets()` alone; `UseBlazorFrameworkFiles()` next to it makes `_framework` requests fail with a 500.
- Uppercase product codes with the invariant culture: Turkish culture turns `i` into `İ`.

## Agent skills

### Issue tracker

Issues live as local markdown files under `.scratch/<feature>/`. See `docs/agents/issue-tracker.md`.

### Triage labels

Default five-role vocabulary (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`). See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.
