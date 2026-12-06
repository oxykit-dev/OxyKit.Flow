# Changelog

Format: [Keep a Changelog](https://keepachangelog.com/en/1.0.0/).

## [Unreleased]

### Added

- `Dockerfile` + `.github/workflows/docker.yml`: multi-arch image `ghcr.io/oxykit-dev/oxykit-flow` (release tags, `edge` from master)
- Request/artifact size caps: `Jobs:MaxRequestBodyBytes`, `Jobs:MaxRenderBodyChars`, `Artifacts:MaxArtifactBytes`
- Composite job indexes `(Status, CreatedAt)` and `(Status, ProcessingStartedAt)`

### Security

- Webhook SSRF hardening: reject private/loopback literal hosts and URL credentials; disable redirects; connect-time IP block
- Constant-time API-key compare (SHA-256 + `FixedTimeEquals`)

### Fixed

- Refresh processing lease before each job execute so later batch members are not reclaimed while earlier jobs still run

### Removed

- `deploy/compose/` and the `Compose E2E` workflow: the suite Compose stack, Mail bootstrap and smoke test moved to [oxykit-compose](https://github.com/oxykit-dev/oxykit-compose), which runs published images

## [0.1.3] - 2026-11-06

### Added

- Mail output: optional `templateId` + `data` on a delivery (pass-through to OxyKit.Mail; artifact still attached). Create-time validation requires a JSON object `data` and a simple `templateId`
- Dual auth: `X-OxyKit-Flow-Key` or Mail JWT (`Security:Jwt`, same triple as Mail). API key is Admin. JWT Admin creates and retries; Admin|User reads; Sender has no job access

### Fixed

- `compose-bootstrap-mail.sh`: pass the `.env` body into `re.sub` when rewriting `FLOW_MAIL_API_KEY` (compose-e2e was crashing after minting the key)

## [0.1.2] - 2026-11-04

### Added

- **Render artifact cache:** filesystem under `Artifacts:Root` (default `data/artifacts`); delivery-only retries reuse cached bytes instead of re-calling Render. Cleared on `Completed`; kept on `DeadLettered` / admin requeue. Compose sets `Artifacts__Root=/data/artifacts`
- **Terminal webhooks:** optional create-time `webhookUrl` (or host `Webhooks:DefaultUrl`); best-effort POST of job payload on `Completed` / `DeadLettered`. Optional `Webhooks:SigningSecret` → `X-OxyKit-Flow-Signature: sha256=…`. Failures never change job status
- Suite `scripts/compose-bootstrap-mail.sh` (mirrored in `deploy/compose/`) — mint Mail API key, write `FLOW_MAIL_API_KEY`, recreate Flow; used by `compose-e2e.sh`
- Per-output **zip packaging**: optional `"zip": true` on a delivery wraps the single render artifact (`System.IO.Compression`) before `file` / `mail` / `ftp` / `sftp` — not a separate provider. Path destinations naming a file are rewritten to `.zip` when needed; directory destinations and mail To addresses use the packaged `Artifact.FileName`. Password-protected and multi-entry archives remain deferred.
- **file / ftp / sftp:** write to `*.partial` then rename into the final path (overwrite) to avoid sibling finals after a mid-write crash; retry after checkpoint miss still overwrites the final path
- Observability via NuGet `OxyKit.Observability` + `OxyKit.OpenTelemetry` (JSON console, `X-Correlation-Id` + outbound propagation, optional OTLP); `FlowTelemetry` job meters/Activity
- Multi-provider job store: `OxyKit.Flow.Infrastructure` + `Infrastructure.Sqlite` / `Infrastructure.Postgres` (Mail-aligned `DatabaseProvider` switch)
- Atomic job claim: SQLite write transaction; PostgreSQL `FOR UPDATE SKIP LOCKED` (multi-worker safe)
- EF migrations per provider (`scripts/AddEfMigration.*.ps1`); startup applies `Migrate()` instead of `EnsureCreated`
- Per-output `JobDelivery` checkpoints — retries skip already-succeeded outputs; job GET includes `deliveries`
- Mail output sends `Idempotency-Key: {jobId:N}:{ordinal}` and stores Mail `emailId` on the delivery
- Hoppscotch **Jobs — mail** folder (canonical Flow→Render→Mail smoke; env `mailTo` / `mailJobId`)
- Compose golden-path CI (`deploy/compose/` + `.github/workflows/compose-e2e.yml`) — Flow→Render→file + Mail accept
- Job admin: `GET /api/v1/jobs` (optional `status`, `limit`) and `POST /api/v1/jobs/{id}/retry` for DeadLettered jobs
- Hoppscotch **Jobs — admin** folder

### Changed

- Connection strings: `SQLiteConnection` / `PostgreSQLConnection` (replaces `ConnectionStrings:Flow`)
- Default remains **SQLite** for local / Compose; set `DatabaseProvider=PostgreSQL` for shared durable store
- Local DBs created with `EnsureCreated` are not migration-aware — delete `data/oxykit-flow.db` (or Compose `flow-data` volume) once after upgrading
- `IOutputProvider.SendAsync` takes `DeliveryContext` and returns `DeliveryResult`
- Job executor skips render when all deliveries are already succeeded; idempotency races require a unique-constraint violation (not any `DbUpdateException`)
- Job executor asserts `JobDelivery.Provider` matches `OutputsJson` before send

## [0.1.0] - 2026-10-22

### Added

- `OxyKit.Flow.Abstractions` — shared `IDocumentRenderer` / `RenderRequest` / `Artifact` for host and plugins
- Pluggable render engines: `Render:Engines` with `Kind=oxykit|assembly`; optional `render.engine` on jobs (default `oxykit-render`)
- `Kind=assembly` loads a third-party DLL + type (no host code changes)
- Automated tests (`tests/OxyKit.Flow.Tests`)
- Hoppscotch smoke (`hoppscotch/`)
- FTP / SFTP output providers (named transfer profiles)
- GitHub Release workflow: framework-dependent app zips (`linux-x64`, `win-x64`, `osx-arm64`)

### Changed

- Default engine depends on **`OxyKit.Render.Client` NuGet** (`0.1.2`) instead of a sibling `ProjectReference`
- Built-in and third-party engines share `IDocumentRenderer`; `JobExecutor` resolves by name
- Config prefers `Render:Engines:{name}`; legacy `OxyKit.Render` still seeds the default engine
- Host pattern: **FastEndpoints + ErrorOr** + `FlowEndpoint` / `SendOnErrorAsync` (Mail-aligned DX); Jobs under `Features/Jobs/`
- API-key auth via authentication scheme (replaces middleware); Scalar + OpenAPI in Development (`/openapi/v1.json`, `ShortSchemaNames`)
- Repo layout: host under `src/OxyKit.Flow/` (suite-aligned `*.slnx`)
- Tests: **xunit.v3.mtp-v2** (`OutputType=Exe`, `global.json` → Microsoft.Testing.Platform)
- Dev API keys live in `appsettings.Development.json` only (base `appsettings.json` ships without secrets)
