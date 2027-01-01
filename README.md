![Configurite — Secure SQLite Config](https://raw.githubusercontent.com/hacioguz/Configurite/main/assets/logo-400.png)

# Configurite

**English** | [Türkçe](https://github.com/hacioguz/Configurite/blob/main/README.tr.md)

> Secure, encrypted SQLite-backed configuration provider for ASP.NET Core / .NET 8+

[![CI](https://github.com/hacioguz/configurite/actions/workflows/ci.yml/badge.svg)](https://github.com/hacioguz/configurite/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)
[![.NET 8 / 9 / 10 / 11](https://img.shields.io/badge/.NET-8%20%2F%209%20%2F%2010%20%2F%2011-512BD4)](https://dotnet.microsoft.com/)

Configurite takes the place of `appsettings.json`. Settings live in one SQLite file, secrets in it are encrypted, and your code keeps reading them through `IConfiguration`.

![Settings move from JSON files into an encrypted SQLite file; Configurite decrypts them in memory for your code](https://raw.githubusercontent.com/hacioguz/Configurite/main/docs/images/overview.en.svg)

*The master key never goes into the database. Without it the encrypted values cannot be read.*

## Quick start

Install the library and the command-line tool:

```bash
dotnet add package Configurite
dotnet tool install -g Configurite.Cli
```

Create a master key. Keep a copy somewhere safe: without it the encrypted values are lost.

```bash
mkdir -p ~/.configurite && openssl rand -base64 32 > ~/.configurite/master.key && chmod 600 ~/.configurite/master.key
```

Move your `appsettings*.json` files into a database, encrypting the secrets:

```bash
configurite migrate ./appsettings.db . --encrypt "ConnectionStrings:*" --encrypt "*:Password" --encrypt "*:ApiKey"
```

Read from it:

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

`builder.Configuration["ConnectionStrings:Default"]` now returns the decrypted value. Once it works, delete the secrets from the JSON files.

A relative `DatabasePath` is resolved against the build output folder, not the project folder; that is why the example gives the full path.

## Packages

| Package | What it does |
|---|---|
| [Configurite](https://www.nuget.org/packages/Configurite/) | The configuration provider |
| [Configurite.Cli](https://www.nuget.org/packages/Configurite.Cli/) | `configurite` command: migrate, edit, rotate the key, export |
| [Configurite.AdminUI](https://www.nuget.org/packages/Configurite.AdminUI/) | Web admin panel for ASP.NET Core, in English and Turkish |
| [Configurite.Postgres](https://www.nuget.org/packages/Configurite.Postgres/) | PostgreSQL store for your own loading code. The provider, CLI and admin panel work with SQLite only for now |

The first number of the version is your .NET version:

| Your project | Version |
|---|---|
| `net8.0` | `8.*` |
| `net9.0` | `9.*` |
| `net10.0` | `10.*` |
| `net11.0` | `11.*` |

.NET 8 and .NET 9 left Microsoft support on 2026-11-10; start new projects on .NET 10 or 11.

> **Upgrading from 8.0, 9.0 or 10.0?** Older releases can't read values written by 8.1, 9.1, 10.1, 11.1 and later. Read the [release notes](https://github.com/hacioguz/Configurite/blob/main/docs/release-notes/v11.1.0.md#english) first.

## Features

- **Encryption**: AES-256-GCM with a PBKDF2-derived key. Each value works only for its own key and environment.
- **Overwrite on delete**: deleted and replaced values are overwritten with zeros in the SQLite file. Copies in your backups stay.
- **Hot reload**: a saved change reaches `IOptionsMonitor<T>` without a restart.
- **Read-only access is enough**: the application can load and hot-reload from a read-only file or mount. Only the admin panel needs write access.
- **Environments**: `Development`, `Production` and others in one file, with the usual override order.
- **Key rotation**: every value is re-encrypted in one transaction.
- **Audit log**: changes made in the admin panel, and every secret revealed there.
- **Logs, traces and metrics**: `ILogger` and OpenTelemetry.
- **Verifiable packages**: each release carries an SBOM and a signed provenance statement.

## Documentation

- [Developer guide](https://github.com/hacioguz/Configurite/blob/main/docs/en/developer-guide.md), from an empty project to production
- [Documentation](https://github.com/hacioguz/Configurite/blob/main/docs/en/README.md)
- [Documentation site](https://hacioguz.github.io/Configurite/), searchable, with the API reference
- [Security policy](https://github.com/hacioguz/Configurite/blob/main/SECURITY.md) and [contributing guide](https://github.com/hacioguz/Configurite/blob/main/CONTRIBUTING.md)

## License

MIT, see [LICENSE](https://github.com/hacioguz/Configurite/blob/main/LICENSE)
