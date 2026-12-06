# OxyKit.Flow - agent guide

Token-efficient map. Prefer this over exploring the tree.

## What it is

**OxyKit** suite core. **MIT** · v0.1 — host releases as app zips only (no Flow NuGet). See `docs/RELEASE.md`.

.NET 10 **Web host**: accepts **jobs** (render + deliver), persists them (**SQLite** or **PostgreSQL**), processes via a background queue. **Does not generate documents** in-process.

**Host pattern (DX):** FastEndpoints + ErrorOr + `FlowEndpoint` + `SendOnErrorAsync` — same family as **OxyKit.Mail** (not Minimal APIs).

Companion engine: HTTP to OxyKit.Render via named `IDocumentRenderer` (default `oxykit-render` uses **`OxyKit.Render.Client` NuGet** — never `OxyKit.Render.Core`). Third-party engines: `OxyKit.Flow.Abstractions` + `Kind=assembly` config (no host fork). Mail delivery is HTTP only.

## Open these first

| Task | Read |
|------|------|
| Vision | `src/OxyKit.Flow/PHILOSOPHY.md` |
| DI / startup | `src/OxyKit.Flow/Program.cs`, `Common/Extensions/` |
| ErrorOr → HTTP | `src/OxyKit.Flow/Common/FlowEndpoint.cs` |
| Auth (API key + Mail JWT) | `src/OxyKit.Flow/Security/ApiKeyAuthHandler.cs`, `Common/Extensions/ServiceCollectionExtensions.cs` |
| Create / get / list / retry jobs | `src/OxyKit.Flow/Features/Jobs/` |
| Job service | `src/OxyKit.Flow/Features/Jobs/Services/JobService.cs` |
| Execute + queue | `src/OxyKit.Flow/Services/JobExecutor.cs`, `JobQueueProcessor.cs` |
| DB / claim | `src/OxyKit.Flow.Infrastructure/` + `Infrastructure.{Sqlite,Postgres}/` (`IJobClaimStore`) |
| Migrations | `scripts/AddEfMigration.*.ps1`, provider `Migrations/` |
| Abstractions | `src/OxyKit.Flow.Abstractions/` (`IDocumentRenderer`, `Artifact`) |
| Render engines | `src/OxyKit.Flow/Renderers/` + `AddDocumentRenderers` (`Render:Engines`) |
| Outputs | `src/OxyKit.Flow/Outputs/` |
| OxyKit.Render API | `../OxyKit.Render/AGENTS.md` |
| Tests | `tests/OxyKit.Flow.Tests/` |
| Hoppscotch | `hoppscotch/` (do not paste JSON into chat) |
| Docker image | `Dockerfile` + `.github/workflows/docker.yml` (Compose stack + E2E: [oxykit-compose](https://github.com/oxykit-dev/oxykit-compose)) |

Ignore `bin/`, `obj/`, `data/`, `output/`, `TestResults/`, `artifacts/`.

## Layout

```text
OxyKit.Flow.slnx
src/OxyKit.Flow.Abstractions/              IDocumentRenderer, RenderRequest, Artifact (packable)
src/OxyKit.Flow.Infrastructure/            Job, JobDelivery, FlowDbContext, IJobClaimStore
src/OxyKit.Flow.Infrastructure.Sqlite/     UseSqlite + transaction claim + Migrations
src/OxyKit.Flow.Infrastructure.Postgres/   UseNpgsql + SKIP LOCKED claim + Migrations
src/OxyKit.Flow/
  Features/Jobs/           Create/Get endpoints, DTOs, validator, JobService (ErrorOr)
  Common/                  FlowEndpoint, AuthSchemes, Extensions (AddOxyKitFlowDatabase)
  Security/                ApiKeyAuthHandler (+ Bearer JWT dual-auth)
  Services/                JobExecutor, JobQueueProcessor, options, serializers
  Renderers/               OxyKitRenderEngine, assembly loader, validator
  Outputs/                 IOutputProvider, File, Mail, Ftp, Sftp
  PHILOSOPHY.md
  appsettings.json
  data/                    SQLite file (gitignored)
tests/OxyKit.Flow.Tests/
hoppscotch/
```

## Pipeline

`POST /api/v1/jobs` (+ optional `Idempotency-Key`, optional `webhookUrl`) -> persist `Job` + `JobDelivery` rows (Queued) ->
`IJobClaimStore` claims (SQLite tx / Postgres `SKIP LOCKED`) -> `JobExecutor` (load artifact cache or render via `IDocumentRenderer`) ->
each pending `IOutputProvider` (skip succeeded; Mail sends `Idempotency-Key`) -> `Completed` / re-queue / `DeadLettered` ->
optional webhook POST → delete artifact cache on `Completed`.

Admin: `GET /api/v1/jobs` (`status`, `limit` 1–100) · `POST /api/v1/jobs/{id}/retry` (DeadLettered only → Queued, fresh attempts; succeeded deliveries stay skipped).

| Config | Values |
|--------|--------|
| `DatabaseProvider` | `SQLite` (default) \| `PostgreSQL` |
| `ConnectionStrings:SQLiteConnection` | e.g. `Data Source=data/oxykit-flow.db` |
| `ConnectionStrings:PostgreSQLConnection` | e.g. `Host=…;Database=oxykit_flow;…` |
| `Artifacts:Root` | filesystem cache root (default `data/artifacts`; compose `/data/artifacts`) |
| `Artifacts:MaxArtifactBytes` | max cached render bytes (default 50 MiB) |
| `Jobs:MaxRequestBodyBytes` | Kestrel max request body (default 10 MiB) |
| `Jobs:MaxRenderBodyChars` | max `render.body` JSON length (default 5 MiB chars) |
| `Webhooks:DefaultUrl` | fallback absolute http(s) URL when job omits `webhookUrl` (public hosts only) |
| `Webhooks:SigningSecret` | optional HMAC-SHA256 over POST body → `X-OxyKit-Flow-Signature` |
| `Webhooks:TimeoutSeconds` | best-effort POST timeout (default 5) |

Use **PostgreSQL** when running multiple Flow workers against one store.

Default engine name: **`oxykit-render`**. Config under `Render:Engines:{name}`:

| Kind | Registers |
|------|-----------|
| `oxykit` (default) | Built-in `OxyKitRenderEngine` + `BaseAddress` / `ApiKey` |
| `assembly` | Load `Assembly` + `Type` implementing `IDocumentRenderer` (config key == `Name`) |

Legacy `OxyKit.Render` still seeds the default. Optional job field `render.engine`.

| Name | Destination | Notes |
|------|-------------|-------|
| `file` | filesystem path | writes bytes |
| `mail` | To address | `POST /api/v1/email/send`; optional `subject` / `body`, or `templateId` + `data` (Mail pack). Artifact still attached. Mail owns SMTP; 200/202 + `emailId` + status `sent`/`accepted`/`scheduled` = output done — **do not** re-send on `accepted` |
| `ftp` | remote path | Named profile in `Outputs:Transfer:Profiles` (`Protocol: ftp`); optional FTPS via `UseSsl`. Job requires `profile`. Validated at create time |
| `sftp` | remote path | Named profile (`Protocol: sftp`); password and/or `PrivateKeyPath`. Job requires `profile`. Validated at create time |

**Zip packaging (not a provider):** optional `"zip": true` on any delivery — `ArtifactZipPackager` wraps the single render artifact then the real provider runs. File/ftp/sftp paths that name a file get a `.zip` extension when missing; directory destinations and mail To use packaged `FileName`. Password / multi-entry deferred. Cloud retain stays a separate module.

## Observability

Shared libs (NuGet): `OxyKit.Observability` + `OxyKit.OpenTelemetry` — see [Observability AGENTS](https://github.com/oxykit-dev/OxyKit.Observability/blob/master/AGENTS.md).

- **Logs / correlation:** `AddOxyKitJsonConsole` + `UseOxyKitCorrelation`; outbound Mail/Render via `CorrelationIdPropagatingHandler`
- **OTel:** `AddOxyKitOpenTelemetry` with `FlowTelemetry` source/meter names; off by default
- Product meters stay in `Common/Observability/FlowTelemetry.cs`

## Hard constraints

- **No in-process generators** - render via named HTTP engines (`IDocumentRenderer`)
- Default engine uses **`OxyKit.Render.Client` only** - never Core; Mail is HTTP only
- Third-party engines depend on **`OxyKit.Flow.Abstractions`** only — register via config (`Kind=assembly`), do not fork the host
- Endpoints inherit `FlowEndpoint*` + `SendOnErrorAsync`; services return `ErrorOr` when failure is possible
- Render routing: job `render.engine` == `IDocumentRenderer.Name` (default `oxykit-render`)
- Output routing: job `provider` == `IOutputProvider.Name`
- Client idempotency via unique `Idempotency-Key`; processor claim via `IJobClaimStore` (provider-specific) + status
- Delivery checkpoints: `JobDelivery` per output; retries skip `Succeeded`; Mail key `{jobId:N}:{ordinal}`
- Artifact cache: `IArtifactCache` / `FileArtifactCache` under `Artifacts:Root`; skip Render on delivery-only retry; clear on `Completed`
- Webhooks: best-effort only (`IJobWebhookDispatcher`); never fail or re-queue the job on webhook errors. Reject private/loopback literal hosts + URL credentials; no redirects; connect-time IP block
- Queue lease: refresh `ProcessingStartedAt` immediately before each job execute (batch claim alone must not expire later members)
- **Mail output:** Flow owns the job; Mail owns delivery. Fail/re-queue the job only when Mail rejects the handoff (non-2xx or missing `emailId`). Requires `OxyKit.Mail:ApiKey` (compose: oxykit-compose `./scripts/bootstrap-mail.sh` or manual `FLOW_MAIL_API_KEY` + Flow restart) — empty key → mail deliveries fail
- **file / ftp / sftp:** checkpoint skip on retry; write via `*.partial` then rename/move into the final path (overwrite). Crash mid-write leaves partial, not a second final sibling; crash after finalize but before Flow saves `Succeeded` still re-sends (overwrite). Mail hole closed via `Idempotency-Key`
- **FTP/SFTP:** in-process providers; credentials only in `Outputs:Transfer:Profiles`; validate profile + protocol at job create (`TransferOutputValidator`)
- No secrets in source - config / user secrets
- `Security:ApiKey` required at startup (ValidateOnStart; not the placeholder). Optional `Security:Jwt` validates Mail tokens. Policies: `JobsWrite` = API key or JWT Admin; `JobsRead` = API key or JWT Admin|User. A present API-key header selects that scheme (it does not fall through to Bearer)

## Add a route / output / render engine

1. Flat files under `src/OxyKit.Flow/Features/{Feature}/` (subfolders only `Services/` when needed)
2. Inherit `FlowEndpoint*`; `Configure()`: route, `Version(1)`, `AuthSchemes(AuthSchemeNames.ApiKeyOrBearer)`, `Policies(...)` (`JobsWrite` or `JobsRead`), Summary
3. `SendOnErrorAsync` for failures; DTOs only — never EF entities
4. Validate at create time when possible (e.g. transfer profiles, render engines)
5. **New output (in-repo):** implement `IOutputProvider`, register in `Program.cs`
6. **New oxykit-shaped sidecar:** `Render:Engines:{name}` with `Kind=oxykit` + BaseAddress
7. **Third-party / exotic engine:** class lib → `OxyKit.Flow.Abstractions`; implement `IDocumentRenderer`; drop DLL; `Kind=assembly` + Assembly/Type (config key == `Name`)
8. Tests under `tests/OxyKit.Flow.Tests/` (xUnit v3 / MTP; `dotnet test --project …`); public surface → Hoppscotch
9. Note in `CHANGELOG.md` `[Unreleased]` when behavior changes

## Commands

```bash
cd OxyKit.Flow
# Terminal A — Render
dotnet run --project ../OxyKit.Render/src/OxyKit.Render.Api   # :5066
# Terminal B — Flow
dotnet run --project src/OxyKit.Flow/OxyKit.Flow.csproj        # :5077  Scalar /scalar (Development)
dotnet test --project tests/OxyKit.Flow.Tests/OxyKit.Flow.Tests.csproj
```

Dev key: `X-OxyKit-Flow-Key: dev-flow-key`.  
Hoppscotch: import `hoppscotch/*`, env **OxyKit.Flow Local**, run folders in order — **Jobs — file** (Render) then optional **Jobs — mail** (Render + Mail + `mailTo` / Flow Mail API key).

## Docker image

`Dockerfile` (context = repo root) + `.github/workflows/docker.yml` publish `ghcr.io/oxykit-dev/oxykit-flow` for linux/amd64 + arm64: `v*` tag → `X.Y.Z`, `X.Y`, `latest`; `master` → `edge`; every build → `sha-<short>`. PRs build without pushing. The Compose stack + smoke test live in [oxykit-compose](https://github.com/oxykit-dev/oxykit-compose).

## Docs policy

- Suite map: `../AGENTS.md` (Mail+Flow = FE/ErrorOr for DX; Render = Minimal APIs for resources/size)
- Prefer editing the smallest owner (new output type ≠ changing executor unless needed)
- Do not dump Hoppscotch JSON into agent context
