---
title: Introducing Configurite — encrypted SQLite-backed configuration for ASP.NET Core
date: 2027-01-01
tags: [.NET, ASP.NET Core, configuration, security, SQLite]
---

# Introducing Configurite

> *Drop-in replacement for `appsettings.json`. AES-256-GCM encryption at rest, hot reload, audit log, web admin UI, and a dotnet tool — all 4 packages ship as one coordinated release.*

If you've ever opened a teammate's pull request and noticed `appsettings.Production.json` carrying real database passwords, this post is for you.

## The problem with `appsettings.json`

`appsettings.json` is .NET's defacto runtime config. It's wonderful for non-secrets — log levels, feature flags, tunables — and dangerous for everything else:

- **Plaintext on disk.** Anyone with read access to the file (CI logs, container images, backup tapes, accidental git pushes) sees your secrets.
- **No audit.** Who changed `ConnectionStrings:Default` last Tuesday? Nobody knows.
- **One file per environment.** Override semantics are crisp but the file proliferation is real.
- **No editing without redeploying.** Operations runbooks mention "edit `appsettings.json` then restart the pod".

The cloud answer is "use a secrets manager" — Vault, KMS, Key Vault. They work. They're also another piece of infrastructure to run, secure, observe, and pay for. For services that don't need a global secret backbone, the cloud answer is overkill.

**Configurite is the in-between.** A single SQLite file replaces `appsettings.json`. The values you mark as encrypted ride AES-256-GCM with PBKDF2-HMAC-SHA256 key derivation. Plain values stay plain (your `Logging:LogLevel:Default` doesn't need encryption). The whole thing keeps the standard `IConfiguration` API, hot reload, and dotnet ecosystem niceties.

## What you actually write

```csharp
using Configurite;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath   = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
    opts.Environment    = builder.Environment.EnvironmentName;
    opts.ReloadOnChange = true;
});

var app = builder.Build();
app.Run();
```

That's it. The first run creates the schema, every subsequent run loads from SQLite. `IConfiguration["ConnectionStrings:Default"]` returns a decrypted string transparently. `IOptionsMonitor<T>` reacts to file changes through the standard hot reload pipeline.

## What you get out of the box

The 8.1 / 9.1 / 10.1 / 11.1 release ships **four NuGet packages** in lockstep:

| Package | Purpose | Size |
|---|---|---|
| `Configurite` | The configuration provider library. | 140 KB |
| `Configurite.Cli` | `configurite` command-line tool — migrate, rotate, audit, export. | 27 MB |
| `Configurite.AdminUI` | Drop-in web admin panel for any ASP.NET Core app. | 110 KB |
| `Configurite.Postgres` | `IConfiguriteStore` implementation backed by PostgreSQL. | 100 KB |

You install one, two, or all four. They version together: install `Configurite 9.x` and you can pull `Configurite.AdminUI 9.x` knowing they're source-compatible.

## Migration: stop shipping JSON, start shipping a database

```bash
configurite migrate ./appsettings.db ./config-folder \
    --encrypt "ConnectionStrings:*" \
    --encrypt "*:Password" \
    --encrypt "*:ApiKey"
```

That single command:

1. Reads every `appsettings.json` and `appsettings.{Env}.json` in `./config-folder`.
2. Flattens nested keys into `:`-separated paths the .NET configuration system uses.
3. Detects the environment from each file name (`.Production.json` → `Environment = "Production"`).
4. Writes plain values directly; encrypts values matching any of the glob patterns.
5. Reports a one-line summary: `migrated 2 file(s): 9 written, 2 encrypted, 0 skipped`.

Keep the resulting `appsettings.db` out of Git. Without the master key the encrypted values can't realistically be recovered (AES-256, PBKDF2 with 600 000 iterations, a fresh salt per database), but everything you didn't encrypt is readable, and old copies stay in the history. Add `*.db` to `.gitignore` and deliver the file separately from the code.

A reverse exporter is shipped too:

```bash
configurite export ./appsettings.db ./out --per-env --decrypt --master-key-file ./master.key
```

So you can roll back to JSON if you ever want to. (Or compare versions of your config across time; the audit log makes that easier still.)

## The encryption story

Crypto layers, and why each:

- **AES-256-GCM** for the data cipher. Authenticated encryption — tampering throws on read. NIST-approved and part of .NET itself (`AesGcm`).
- **Every value is tied to its key and environment.** An encrypted password copied into another row, say one your app prints on a page, doesn't decrypt there.
- **PBKDF2-HMAC-SHA256** with 600 000 iterations for key derivation, the number OWASP recommends for SHA-256. Also built into .NET. We considered Argon2id — it's the modern winner against GPU attacks, but adding a third-party crypto package would expand the trust surface, and PBKDF2 with a generous iteration count is plenty for a config-secret use case.
- **Per-database 32-byte salt**, persisted in a `Metadata` table, never stored alongside the master key.
- **Per-encryption 12-byte nonce** generated via `RandomNumberGenerator.GetBytes`. Identical plaintexts never produce identical ciphertexts.
- **Master key** resolved from a fallback chain: option → env var → key file at `~/.configurite/master.key`. Never persisted in the database. We document the operational story in detail; in short: don't co-locate the key with the data.

You can also name the keys that must never sit in the database as plain text. If someone swaps your encrypted connection string for one that points to their own server, the app refuses to load it:

```csharp
opts.RequireEncryptedKeys.Add("ConnectionStrings:*");
```

The app doesn't need write access to its own settings either. Mount the database read-only and it loads and hot-reloads as usual, so someone who breaks into the app can't change its configuration. Only the admin panel has to write.

Old values don't linger either. SQLite normally just marks the space of a deleted row as free, so last year's password can still be read from the file. Configurite has it overwrite deleted and replaced values with zeros. A copy can stay in the `-wal` file until the last app using the database closes it, and your backups keep theirs, so a leaked password still has to be changed at its source.

The whole thing is documented in [docs/en/security.md](https://github.com/hacioguz/configurite/blob/main/docs/en/security.md) — threat model, six concrete attack scenarios including the ones we don't stop, and a production checklist.

## Hot reload that actually works

`ReloadOnChange = true` and you're done:

```csharp
public sealed class GreetingService(IOptionsMonitor<GreetingOptions> opts)
{
    public string CurrentMessage => opts.CurrentValue.Message;
    public void StartListening() => opts.OnChange(o => Console.WriteLine($"new: {o.Message}"));
}
```

Under the hood:

1. `FileSystemWatcher` on the database directory, filtering for the .db file plus its `-journal` / `-wal` / `-shm` siblings, backed by a once-a-second check for changes the operating system doesn't report.
2. 250 ms debounce — a single SQLite commit fires multiple file events, all coalesced into one reload.
3. Provider re-reads, decrypts, signals `OnReload()` via `IChangeToken`. `IOptionsMonitor<T>` propagates.
4. Failures inside the callback (transient file lock during a write) are logged; the app keeps its last good values and the watcher stays alive.

Tested under all four .NET versions (8 / 9 / 10 / 11) on Linux, macOS, and Windows.

## Atomic key rotation

A built-in helper replaces the master key in one step:

```csharp
using var rotator = new ConfiguriteKeyRotator(dbPath);
var result = rotator.Rotate(oldKey, newKey);
Console.WriteLine($"{result.RowsRotated} rows re-encrypted under the new key.");
```

Or from the CLI:

```bash
configurite rotate ./appsettings.db --old-file ./old.key --new-file ./new.key
```

The keys come from files, so they don't show up in the process list or your shell history.

The whole rotation runs inside one SQLite transaction:

1. **Begin transaction** and take the write lock, so nothing changes underneath.
2. Decrypt every `IsEncrypted = 1` row with the old key into memory. Generate a fresh salt, write it to `Metadata`. Build a new encryptor. Replace every row's ciphertext.
3. **Commit.** Or, on any error, roll back fully — the database stays on the **old** key. There is no partial state.

Running apps keep working with the values they have loaded; restart them with the new key.

Wrong old key throws `CryptographicException` *before* any write happens. We have a test that captures the original ciphertext byte-for-byte and verifies it's untouched after a failed rotation.

## The admin UI

Sometimes you need to edit a value. Sometimes you want to see what's there.

```csharp
builder.Services.AddHttpContextAccessor();
builder.Services.AddConfiguriteAdmin(opts =>
{
    opts.DatabasePath    = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
    opts.DefaultLanguage = "en";   // or "tr"
});

app.MapConfiguriteAdmin("/configurite-admin")
   .RequireAuthorization("ConfiguriteAdmin");
```

You get three pages at `/configurite-admin`:

- **Dashboard** — total rows, encrypted count, environments, schema version, audit count.
- **Keys** — browse, filter by environment, add, delete, reveal encrypted values on demand.
- **Audit log** — last 200 entries, reverse-chronological, who changed what when.

It's dependency-free server-rendered HTML — no JS framework, no Razor compilation, no Blazor runtime. It's intentionally minimal because **you own the auth** (`RequireAuthorization`), and because admin UI complexity is a footgun in production. Every form carries an antiforgery token, so another site can't submit it through your browser. The app that hosts the panel needs write access to the database.

The audit log table sits in the same SQLite database (`AuditLog`); it records every change made in the admin UI, and every time an encrypted value is revealed there. Changes made with the CLI are not recorded. Programmatic `IConfiguriteAuditLog` lets you write to it from your own code too.

## Observability

Pass an `ILogger`:

```csharp
opts.Logger = loggerFactory.CreateLogger("Configurite");
```

You get five `EventId`-tagged messages: load completed, optional missing, required missing, reload completed, reload failed. All compiled via `LoggerMessage` source generators — zero allocations when the level is disabled.

Subscribe to the OpenTelemetry `ActivitySource` and `Meter`:

```csharp
.WithTracing(t => t.AddSource(ConfiguriteTelemetry.SourceName))
.WithMetrics(m => m.AddMeter(ConfiguriteTelemetry.MeterName))
```

Activities and metrics:

- `Configurite.Load` activity with `database`, `environment`, `rows.total`, `rows.decrypted` tags.
- `configurite.loads.total`, `configurite.reloads.total`, `configurite.decryptions.total`, `configurite.watcher.errors.total` counters.
- `configurite.load.duration` histogram (p50/p99 ready).

Standard .NET tools, standard wiring, zero proprietary telemetry pipeline.

## Performance

The numbers below are from BenchmarkDotNet `--job short` on macOS / Apple Silicon. Reproduce with `dotnet run --project benchmarks/Configurite.Benchmarks -c Release`.

| Operation | Cost |
|---|---|
| AES-GCM encrypt 16 B | 2.0 µs |
| AES-GCM encrypt 4 KB | 4.2 µs |
| PBKDF2 derive (600 000 iterations) | 90 ms (once per process) |
| `TryGet` | 6.6 µs constant |
| `Upsert` (after WAL+synchronous=NORMAL) | 63 µs |
| Provider load 1 000 plain rows | ~470 µs |
| Provider load 1 000 rows, 50 % encrypted | ~93 ms |

The headline: an app with encrypted secrets pays ~90 ms once at startup for PBKDF2; thereafter the per-row decrypt cost is negligible. An app without encryption pays about half a millisecond to load 1 000 keys. Configurite never sits on the request hot path.

## Versioning that actually means something

Configurite uses **TFM-major versioning** — the major component of the package version mirrors the .NET target framework. Library, CLI, AdminUI, and Postgres ship in **lockstep**.

| .NET | Package line |
|---|---|
| `net8.0` | `Configurite 8.x.y` |
| `net9.0` | `Configurite 9.x.y` |
| `net10.0` | `Configurite 10.x.y` |
| `net11.0` | `Configurite 11.x.y` |

You pin to a line via floating ranges:

```xml
<PackageReference Include="Configurite" Version="10.*" />
```

You upgrade to .NET 11 by switching to `11.*`. **No surprise major bumps** in between. Each release produces four separate `.nupkg` files per package from one source tree — same code, four TFMs, four versions.

.NET 8 and .NET 9 left Microsoft support in November 2026. We still publish their lines, but start new projects on .NET 10 or 11.

## Packages you can check

Every package on the GitHub Release page comes with an SBOM and a signed statement of the repository, commit and workflow that built it:

```bash
gh attestation verify Configurite.11.1.0.nupkg --repo hacioguz/Configurite
```

## What's next

No dates yet, but this is what we want to do next:

- **Any store behind `AddConfigurite`**: a factory option so the provider can use any `IConfiguriteStore` (Postgres, your own backend) directly instead of constructing the SQLite store hard-coded.
- **A tamper-evident audit log**: append-only, with hash chaining. Today the log is in the same database, and anyone with write access can edit it.
- **Argon2id**: a second look, if we can have it without a third-party crypto package.

Missing something? Open an issue.

## Try it

```bash
# Library
dotnet add package Configurite

# CLI tool
dotnet tool install -g Configurite.Cli

# Admin UI
dotnet add package Configurite.AdminUI

# PostgreSQL backend
dotnet add package Configurite.Postgres
```

Source, full bilingual documentation (English + Turkish), and benchmarks at the repo. The site is auto-published to GitHub Pages on every main push.

## Why?

Because you should be able to ship a .NET service without a separate secrets manager *or* plaintext secrets in your repo. Because `appsettings.json` solved the wrong half of the problem. Because crypto is hard, and people will pick the wrong primitive (or none) if it's not the easy default.

Configurite is the easy default we wanted. We hope it's the easy default for you too.

— *Configurite contributors, 2027-01-01*
