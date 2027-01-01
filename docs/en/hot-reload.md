# Hot reload

## Enable it

```csharp
builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath   = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
    opts.ReloadOnChange = true;
});
```

The provider then watches the directory containing the database and fires `IChangeToken` whenever the `.db`, `-journal`, `-wal`, or `-shm` file changes. A change is picked up within about 1.5 seconds. Any consumer using `IOptionsMonitor<T>` reacts automatically.

## Mechanism

![A change is noticed by a file event or the once-a-second check, then the database is read again after 250 ms](../images/hot-reload.en.svg)

*Whichever notices first starts the reload.*

1. `FileSystemWatcher` on the database directory, filtered to the four SQLite filenames.
2. A once-a-second check of the size and timestamp of the `.db` and `-wal` files. macOS reports a change only when the file is closed, and pooled SQLite connections keep `-wal` open, so a write from inside the same application would otherwise go unnoticed.
3. A 250 ms debounce window collapses the burst of events from a single commit into one reload.
4. The provider re-reads the database, decrypts encrypted rows with the same master key, and signals `OnReload()`.

Failures inside the callback (e.g. transient file lock during a write) are swallowed — the watcher stays alive and tries again on the next event.

## Reacting to changes

```csharp
public sealed class GreetingService
{
    private readonly IOptionsMonitor<GreetingOptions> _opts;

    public GreetingService(IOptionsMonitor<GreetingOptions> opts)
    {
        _opts = opts;
        _opts.OnChange(o => Console.WriteLine($"new greeting: {o.Message}"));
    }

    public string CurrentMessage => _opts.CurrentValue.Message;
}
```

Updating a row from any tool (CLI, admin UI, your own code) triggers the change without a process restart.

## Caveats

- Some network filesystems and Docker bind mounts emit unreliable events. The once-a-second check usually covers them, as long as they report file sizes and timestamps correctly; test in your target environment.
- Hot reload only re-evaluates Configurite. Other configuration sources (env vars, command line) are unaffected.
- If the master key is rotated while the app is running, the old encryptor stays in memory until disposal — restart to pick up a new key.
