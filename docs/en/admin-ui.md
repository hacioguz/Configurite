# Admin UI

A drop-in web admin panel for Configurite databases. Browse keys, edit values (plain or encrypted), and inspect the audit log without leaving the browser. Bilingual (English / Turkish), zero front-end framework dependencies, ~110 KB nupkg.

## Install

```bash
dotnet add package Configurite.AdminUI
```

## Wire up

```csharp
using Configurite;
using Configurite.AdminUI;

var builder = WebApplication.CreateBuilder(args);

var dbPath = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");

builder.Configuration.AddConfigurite(dbPath);

builder.Services.AddHttpContextAccessor();
builder.Services.AddConfiguriteAdmin(opts =>
{
    opts.DatabasePath    = dbPath;
    opts.DefaultLanguage = "en";   // or "tr"
    opts.EnableAuditLog  = true;
});

var app = builder.Build();

app.MapConfiguriteAdmin("/configurite-admin")
   .RequireAuthorization("ConfiguriteAdmin");   // YOU own the auth policy

app.Run();
```

That's it. Browse to `/configurite-admin`.

## Pages

| Path | Purpose |
|---|---|
| `/configurite-admin/` | Dashboard — total rows, encrypted count, environments, schema version, audit count. |
| `/configurite-admin/keys` | Browse / filter by environment / add / edit / delete / reveal encrypted. |
| `/configurite-admin/audit` | Reverse-chronological audit log (last 200 entries). |

Append `?lang=tr` (or `?lang=en`) to any URL to switch language. The choice is persisted in a `configurite_lang` cookie.

## Audit log

When `EnableAuditLog = true` (the default), every `Upsert` and `Delete` made through the UI is recorded into the `AuditLog` SQLite table. Showing an encrypted value is recorded as `Reveal`; if the entry cannot be written, the value is not shown. The `User` column captures `HttpContext.User.Identity.Name`, so make sure your auth pipeline runs *before* the admin endpoints.

You can also use the audit log programmatically:

```csharp
IConfiguriteAuditLog audit = new SqliteConfiguriteAuditLog(dbPath);
audit.Record("CustomOp", "MyKey", "Production", "ci-bot");
foreach (var entry in audit.ReadRecent(50)) { /* … */ }
```

## Security guidance

The admin UI is **unauthenticated by default** — by design, you wire it up behind your own policy. Recommended pattern:

```csharp
app.MapConfiguriteAdmin("/configurite-admin")
   .RequireAuthorization(policy => policy
       .RequireAuthenticatedUser()
       .RequireRole("Admin"));
```

For internal/intranet apps, network-level restriction (`UseEndpoints` behind a VPN/IP allowlist) is also acceptable.

The UI never displays encrypted values until the user clicks **Show**. The reveal action passes the key+env in the URL; if the panel should never show secrets, run it without a master key; encrypted rows then stay hidden. A value that was altered or copied from another key is not shown; the panel says it cannot be verified.

### Cross-site request forgery

Every form carries an antiforgery token, and a write request without a valid one gets a `400`. `AddConfiguriteAdmin` registers the ASP.NET Core antiforgery service for you; if your app already configures it, your options apply. Two consequences:

- Scripts that POST to `/keys` or `/keys/delete` directly stop working. Use the `configurite` CLI or `SqliteConfiguriteStore` for automation.
- When several instances serve the UI, they must share their [Data Protection keys](https://learn.microsoft.com/aspnet/core/security/data-protection/configuration/overview), otherwise a form opened on one instance is refused by another.

## Schema migration

`EnsureSchema()` upgrades the database on first run:

| Version | Since | Change |
|---|---|---|
| 2 | 8.0.1 / 9.0.1 / 10.0.1 | Adds the `AuditLog` table. Existing data is untouched. |
| 3 | 8.1 / 9.1 / 10.1 / 11.1 | Adds a unique index for global keys and **deletes stale duplicates**. |

Before version 3, updating a key that has no environment added a new row and left the old one behind. The upgrade keeps the last written value of each key and removes the rest. Take a backup first if you need the old values.

Upgrade every application and CLI that writes to the same database together. An older release that updates a global key in a version 3 database fails with a unique constraint error; reading keeps working.
