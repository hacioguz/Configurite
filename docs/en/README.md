# Configurite — English Documentation

> Secure, encrypted SQLite-backed configuration provider for ASP.NET Core / .NET 8+.

## Why Configurite?

`appsettings.json` ships secrets in plain text. Configurite replaces it with an encrypted SQLite file, keeps the standard `IConfiguration` API, and adds:

- **AES-256-GCM** encryption per value (PBKDF2-HMAC-SHA256, 600 000 iterations), tied to its key and environment.
- **Overwrite on delete**: deleted and replaced values are overwritten with zeros in the file.
- **Hot reload** via `FileSystemWatcher` and `IChangeToken`.
- **Read-only operation**: without the admin panel, the application needs no write access to the database.
- **Environment-aware** overrides (`Development`, `Production`, …) in a single file.
- **One-shot migration** from any number of `appsettings*.json` files.

![Settings move from JSON files into an encrypted SQLite file; Configurite decrypts them in memory for your code](../images/overview.en.svg)

*The CLI and the admin panel work on the same database as your application.*

## Table of contents

1. [Getting started](getting-started.md)
2. [Developer guide](developer-guide.md): from an empty project to production
3. [Encryption model](encryption.md)
4. [Migrating from appsettings.json](migration.md)
5. [Hot reload](hot-reload.md)
6. [Key rotation](key-rotation.md)
7. [CLI tool](cli.md)
8. [Admin UI](admin-ui.md)
9. [Benchmarks](benchmarks.md)
10. [Security architecture](security.md)
11. [Observability](observability.md)
12. [PostgreSQL backend](postgres-backend.md)
13. [Versioning policy](versioning.md)
14. [API reference](api-reference.md)

## 30-second quick start

```csharp
using Configurite;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath   = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
    opts.Environment    = builder.Environment.EnvironmentName;
    opts.ReloadOnChange = true;
});
```

A relative `DatabasePath` is resolved against the build output folder, not the project folder; that is why the example gives the full path.

Anywhere downstream:

```csharp
public sealed class HomeController(IConfiguration cfg) : Controller
{
    public string ApiKey => cfg["Auth:ApiKey"]!; // decrypted on Load
}
```

## License

MIT — see [LICENSE](../../LICENSE).
