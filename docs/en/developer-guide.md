# Developer guide

This guide takes a small web API from an empty folder to production with Configurite. It uses .NET 10; on another version only the package line changes. Each section links to the page with the details.

1. [Is it a good fit?](#1-is-it-a-good-fit)
2. [Install and create a key](#2-install-and-create-a-key)
3. [Move the JSON files](#3-move-the-json-files)
4. [Read settings](#4-read-settings)
5. [Environments and order](#5-environments-and-order)
6. [Change a value](#6-change-a-value)
7. [Protect the secrets](#7-protect-the-secrets)
8. [Test your code](#8-test-your-code)
9. [Run in production](#9-run-in-production)
10. [Replace the master key](#10-replace-the-master-key)
11. [Troubleshooting](#11-troubleshooting)

## 1. Is it a good fit?

![Three questions: with a secret manager in place keep using it; for settings shared by several machines use the PostgreSQL store; without a folder that survives a restart Configurite is not a fit; otherwise use it with SQLite](../images/guide-decision.en.svg)

*Configurite suits an application that runs in one place and has no secret manager.*

It encrypts the values you choose and leaves the rest readable. It doesn't protect against someone who has both the database and the key, or who can read the memory of your process. The [threat model](security.md#threat-model) lists what it stops and what it doesn't.

## 2. Install and create a key

```bash
dotnet new webapi --use-controllers --no-openapi -o ShopApi
cd ShopApi
dotnet add package Configurite
dotnet tool install -g Configurite.Cli
```

Create a master key on your machine:

```bash
mkdir -p ~/.configurite
openssl rand -base64 32 > ~/.configurite/master.key
chmod 600 ~/.configurite/master.key
```

![The key is looked for in the MasterKey option, then the CONFIGURITE_MASTER_KEY variable, then the key file; the first one found is used](../images/guide-master-key.en.svg)

*On your own machine the key file is the simplest. In production the key comes from a secret, see section 9.*

Use a different key for each environment, and keep a copy of every key that matters. A lost key can't be recovered, and neither can the values encrypted with it.

## 3. Move the JSON files

Suppose the project has these two files. `appsettings.json`:

```json
{
  "AppName": "Shop",
  "Mail": { "Host": "localhost", "Port": 25, "Password": "dev-password" }
}
```

`appsettings.Production.json`:

```json
{
  "Mail": { "Host": "smtp.shop.local", "Password": "prod-password" }
}
```

Move them into a database and encrypt the passwords:

```bash
configurite migrate ./appsettings.db . --encrypt "ConnectionStrings:*" --encrypt "*:Password" --encrypt "*:ApiKey"
```

![Three appsettings files become rows; the file name sets the environment and matching keys are encrypted](../images/migration.en.svg)

*The environment comes from the file name, encryption from the patterns.*

Look at the result, then delete the JSON files:

```bash
configurite list ./appsettings.db
configurite list ./appsettings.db --env Production
```

Without `--env` the list has only the rows that belong to no environment.

Keep the database out of Git. The passwords in it are encrypted, but everything else is readable, and an old copy stays in the history forever. Add this to `.gitignore`:

```text
*.db
*.db-wal
*.db-shm
*.key
```

More patterns and options: [Migrating from appsettings.json](migration.md).

## 4. Read settings

`MailOptions.cs`:

```csharp
namespace ShopApi;

public sealed class MailOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string Password { get; set; } = "";
}
```

`Program.cs`:

```csharp
using Configurite;
using ShopApi;

var builder = WebApplication.CreateBuilder(args);

var dbPath = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");

builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath   = dbPath;
    opts.Environment    = builder.Environment.EnvironmentName;
    opts.ReloadOnChange = true;
});

builder.Services.Configure<MailOptions>(builder.Configuration.GetSection("Mail"));
builder.Services.AddControllers();

var app = builder.Build();
app.MapControllers();
app.Run();
```

Give the full path, as above. A relative one is resolved against the build output folder, and a wrong path gives you an empty database instead of an error.

`Controllers/MailController.cs`:

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ShopApi.Controllers;

[ApiController]
[Route("mail")]
public sealed class MailController(IOptionsSnapshot<MailOptions> mail) : ControllerBase
{
    [HttpGet("server")]
    public string Server() => $"{mail.Value.Host}:{mail.Value.Port}";
}
```

Nothing here knows about Configurite except `Program.cs`. Passwords arrive decrypted in `mail.Value.Password`.

![After a change IConfiguration and IOptionsMonitor return the new value at once, IOptionsSnapshot from the next request, IOptions after a restart](../images/guide-options.en.svg)

*Use `IOptionsSnapshot` in controllers and `IOptionsMonitor` in singletons.*

## 5. Environments and order

![Rows without an environment and the Production rows are combined; a Production row replaces the one with the same key](../images/guide-environments.en.svg)

*A row for the current environment wins over the row without one.*

Two details cause most of the surprises:

- **Environment names are case-sensitive.** Rows saved for `Production` are not loaded when the application runs as `production`.
- **The last source wins.** `AddConfigurite` comes after the default sources, so it overrides environment variables and command-line arguments. If those should have the last word, add them again after it:

```csharp
builder.Configuration.AddEnvironmentVariables();
```

## 6. Change a value

From the command line:

```bash
configurite set ./appsettings.db Mail:Host smtp2.shop.local --env Production
```

![A change is noticed by a file event or the once-a-second check, then the database is read again after 250 ms](../images/hot-reload.en.svg)

*With `ReloadOnChange` on, a running application sees the change in about 1.5 seconds.*

`set` takes the value as an argument, so it ends up in your shell history and the process list. That's fine for a host name. For a secret use the admin panel.

### Add the admin panel

```bash
dotnet add package Configurite.AdminUI
```

The panel has **no login of its own**. Anyone who can open it can read your secrets, so put it behind the sign-in your application already has. Add to `Program.cs`, before `builder.Build()`:

```csharp
builder.Services.AddHttpContextAccessor();
builder.Services.AddConfiguriteAdmin(opts => opts.DatabasePath = dbPath);
builder.Services.AddAuthorization(opts =>
    opts.AddPolicy("ConfiguriteAdmin", policy => policy.RequireRole("Admin")));
```

and after it:

```csharp
app.MapConfiguriteAdmin("/configurite-admin").RequireAuthorization("ConfiguriteAdmin");
```

with `using Configurite.AdminUI;` at the top.

![The Keys page of the admin panel: an environment filter and a table of keys where encrypted values stay hidden until Show is clicked](../images/guide-admin-panel.en.png)

*Encrypted values stay hidden until someone clicks Show, and that is written to the audit log.*

Changes made with the CLI are not written to the audit log. More: [Admin UI](admin-ui.md), [CLI tool](cli.md).

## 7. Protect the secrets

![The master key and the salt give the data key; AES-256-GCM encrypts the value, ties it to its row, and the result is stored as nonce, ciphertext and tag](../images/encryption.en.svg)

*An encrypted value works only for its own key and environment.*

Encryption hides a secret, but on its own it doesn't stop someone who can write to the database from replacing it with plain text. Say which keys must always be encrypted:

```csharp
builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath        = dbPath;
    opts.Environment         = builder.Environment.EnvironmentName;
    opts.ReloadOnChange      = true;
    opts.RejectUnboundValues = true;
    opts.RequireEncryptedKeys.Add("ConnectionStrings:*");
    opts.RequireEncryptedKeys.Add("*:Password");
    opts.RequireEncryptedKeys.Add("*:ApiKey");
});
```

Now the application doesn't start if one of them is in plain text. If it happens while running, the application keeps its last good values and logs a warning, so pass a `Logger` too: [Observability](observability.md).

`RejectUnboundValues` refuses values written by releases before 8.1, 9.1 and 10.1. In a new project turn it on right away; in an older one [rotate the key first](encryption.md#upgrading-from-an-older-release).

Don't write settings to your own logs. Configurite never logs a decrypted value, but `logger.LogInformation("{Mail}", mail.Password)` does.

## 8. Test your code

Most classes take `IOptions<MailOptions>`, and a test doesn't need a database for them:

```csharp
var options = Options.Create(new MailOptions { Host = "test", Port = 2525 });
```

To test the loading itself, give each test its own database and key. Never use your real key:

```csharp
using Configurite;
using Configurite.Encryption;
using Configurite.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

public sealed class TestDatabase : IDisposable
{
    public const string Key = "only-for-tests-only-for-tests-1234";

    private readonly string _folder = Directory.CreateTempSubdirectory("shop-test-").FullName;

    public string FilePath => Path.Combine(_folder, "test.db");

    public TestDatabase()
    {
        var store = new SqliteConfiguriteStore(FilePath);
        store.EnsureSchema();
        store.Upsert("Mail:Host", "test", isEncrypted: false, environment: null);

        using var encryptor = ConfiguriteEncryption.CreateEncryptor(store, Key);
        store.Upsert("Mail:Password", encryptor.Encrypt("secret", "Mail:Password", null), isEncrypted: true, environment: null);
    }

    public IConfigurationRoot Load() => new ConfigurationBuilder()
        .AddConfigurite(opts =>
        {
            opts.DatabasePath = FilePath;
            opts.MasterKey    = Key;
        })
        .Build();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }
}
```

`ClearAllPools` closes the connections SQLite keeps open; without it Windows doesn't let you delete the file.

## 9. Run in production

![The master key comes from a secret, the database sits on a persistent volume, and their backups are kept apart](../images/guide-deployment.en.svg)

*The key and the database never travel together.*

Three rules apply everywhere:

- **Without the admin panel, read access is enough.** Make the database file and its folder read-only for the application, or mount the volume read-only; changes made by the CLI elsewhere still arrive. With the panel the application needs write access to both, because it saves values and keeps the audit log.
- **No one else gets in.** Run the application as its own user and close the folder to others.
- **One instance per database file.** Don't put the file on a network share. If you run several copies, use the [PostgreSQL store](postgres-backend.md) with your own loading code.

Let the location and the key file be set from outside. Replace the `dbPath` line in `Program.cs`:

```csharp
var dbPath  = builder.Configuration["CONFIG_DB"] ?? Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
var keyFile = builder.Configuration["CONFIG_KEY_FILE"];
var masterKey = keyFile is null ? null : File.ReadAllText(keyFile).Trim();
```

and pass the key to `AddConfigurite`:

```csharp
    opts.MasterKey = masterKey;
```

The panel doesn't take its key from there. If you use it, give it the key as well:

```csharp
builder.Services.AddConfiguriteAdmin(opts =>
{
    opts.DatabasePath = dbPath;
    opts.MasterKey    = masterKey;
});
```

Without `CONFIG_KEY_FILE` the key is looked for as in section 2.

### Docker

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir /data && chown $APP_UID /data
USER $APP_UID
ENV CONFIG_DB=/data/appsettings.db
ENTRYPOINT ["dotnet", "ShopApi.dll"]
```

List the database and the key in `.dockerignore`, otherwise `COPY . .` takes them into the build:

```text
*.db
*.db-*
*.key
bin
obj
```

Create the production key, then make a copy of your database that uses it:

```bash
openssl rand -base64 32 > ./prod.key
sqlite3 ./appsettings.db ".backup './prod.db'"
configurite rotate ./prod.db --old-file ~/.configurite/master.key --new-file ./prod.key
```

Copy it to a volume and start the application. Pick a free port for `SHOP_PORT`:

```bash
docker build -t shopapi .
docker run --rm --user root --entrypoint sh -v shop-data:/data -v "$PWD":/in:ro shopapi \
  -c 'cp /in/prod.db /data/appsettings.db && chown $APP_UID /data/appsettings.db && chmod 600 /data/appsettings.db'
docker run -d --name shopapi -p "127.0.0.1:${SHOP_PORT:-18473}:8080" -v shop-data:/data \
  -v "$PWD/prod.key":/run/secrets/configurite.key:ro -e CONFIG_KEY_FILE=/run/secrets/configurite.key shopapi
```

The container's user has to be able to read `prod.key`. A file is better than a `CONFIGURITE_MASTER_KEY` variable here, because `docker inspect` shows variables.

### Kubernetes

Create the secret once. The chart or manifest only knows its name:

```bash
kubectl create secret generic shopapi-configurite --from-file=master.key=./prod.key
```

The parts that matter in the Deployment:

```yaml
spec:
  replicas: 1
  strategy:
    type: Recreate            # the old pod stops before the new one opens the database
  template:
    spec:
      securityContext:
        runAsNonRoot: true
        runAsUser: 1654       # APP_UID of the .NET images
        fsGroup: 1654         # makes the volume and the secret accessible to the application
      containers:
        - name: shopapi
          image: registry.example.com/shopapi:1.0.0
          env:
            - name: CONFIG_DB
              value: /data/appsettings.db
            - name: CONFIG_KEY_FILE
              value: /run/configurite/master.key
          volumeMounts:
            - { name: data, mountPath: /data }
            - { name: key, mountPath: /run/configurite, readOnly: true }
      volumes:
        - name: data
          persistentVolumeClaim:
            claimName: shopapi-data
        - name: key
          secret:
            secretName: shopapi-configurite
            defaultMode: 0440
```

Put the database on the volume before the first start: run a short-lived pod that mounts the same claim with the same `securityContext`, and copy the file in with `kubectl cp`. Otherwise the application creates an empty database there.

The volume must be `ReadWriteOnce` block storage. If your pods can't have one, SQLite isn't the right store for them.

### Backups

While the application runs, the latest changes may still be in the `-wal` file. Don't copy the `.db` file alone; let SQLite make the copy:

```bash
sqlite3 ./appsettings.db ".backup './backup.db'"
```

Keep the key somewhere else, and try a restore before you need one:

```bash
configurite list ./backup.db --env Production --reveal --master-key-file ./prod.key
```

`--reveal` prints the secrets, so run it where no one is watching the screen or collecting the output.

## 10. Replace the master key

![Values are decrypted with the old key and encrypted with the new one in one transaction; any error leaves the old key in place](../images/key-rotation.en.svg)

*Either every value moves to the new key or none does.*

1. Stop the application and take a backup.
2. Rotate:

   ```bash
   configurite rotate ./appsettings.db --old-file ./old.key --new-file ./new.key
   ```

3. Put the new key in the secret or key file.
4. Start the application and check that it reads an encrypted value.
5. Delete the old key once you no longer need the backups made with it.

An application left running keeps its old values and can't load new ones until it restarts. If a secret itself leaked, rotation isn't enough: change the password at its source too. More: [Key rotation](key-rotation.md).

## 11. Troubleshooting

| What you see | Why | What to do |
|---|---|---|
| Every setting is empty, no error | The path is wrong and a new, empty database was created | Give the full path. Set `CreateIfMissing = false` in production, so a missing file is an error |
| `Configuration key '…' is encrypted but no master key was supplied` | No key in any of the three places | Check the user the application runs as; the key file is looked for in that user's home folder |
| `The encrypted value of '…' could not be verified` | Wrong key, or the value was copied from another row | Try the key with `configurite get`. If you copied the row with SQL, save it again with `set --encrypt` |
| `… matches RequireEncryptedKeys but is stored in plain text` | A secret was saved unencrypted, or someone replaced it | Find out who changed it, then encrypt it |
| `… is in the older format that is not bound to its key` | The value comes from a release before 8.1, 9.1 or 10.1 | Run `configurite rotate` |
| `attempt to write a readonly database` | Something is being saved, for example in the admin panel, without write access | Give the application's user write access to the file and its folder |
| `… is read-only, and its …` | The schema is from an older release, or the last changes are still in the `-wal` file | Run `configurite list` once as a user with write access |
| `UNIQUE constraint failed: Configuration.Key` | An older release is writing to an upgraded database | Upgrade everything that uses the database |
| The Production value isn't used | The environment name differs, often only in case | Run `configurite list --env` with the exact value of `ASPNETCORE_ENVIRONMENT` |
| An environment variable has no effect | Configurite is added last and wins | Add `AddEnvironmentVariables()` after it |
| A change doesn't arrive | `ReloadOnChange` is off, or the class uses `IOptions<T>` | See the drawing in section 4. Then look for `hot-reload failed` in the log |
| The admin panel answers `400` | The form expired, or several instances don't share their Data Protection keys | Reload the page; [share the keys](admin-ui.md#cross-site-request-forgery) |
