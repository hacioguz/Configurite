# Key rotation

## Why rotate?

Master keys leak. Compliance regimes demand periodic rotation. A built-in rotator lets you swap the master key without manual SQL or hand-rolled scripts.

## API

```csharp
using var rotator = new ConfiguriteKeyRotator(dbPath);
var result = rotator.Rotate(oldMasterKey: "old", newMasterKey: "new");

Console.WriteLine($"{result.RowsRotated} rows re-encrypted under the new key.");
```

## Atomicity guarantee

All writes happen inside a single SQLite transaction:

![Rows are decrypted, then the salt and every row are rewritten in one transaction; an error rolls back to the old key](../images/key-rotation.en.svg)

*There is no state in which some rows use the new key and some the old one.*

1. **Read phase** — the database is locked for writing, and every `IsEncrypted = 1` row is decrypted with the old key into memory.
2. **Write phase** — a fresh 32-byte salt is written, then every row is replaced with ciphertext under the new key.
3. **Commit** — only after every row succeeds.

If anything fails — wrong old key, IO error, process crash — the transaction is rolled back and the database stays fully on the **old** key. There is no half-rotated state.

The write lock is taken before the first row is read, so a value another process is saving is either rotated too or has to wait. A process that still holds the **old** key can write with it afterwards, and nobody can read that value any more. Restart or stop such processes before you go on.

Rotation also converts values from older releases to the format that is [bound to its row](encryption.md#bound-to-its-row).

## Recipe: scheduled rotation

```csharp
public sealed class KeyRotationJob(ILogger<KeyRotationJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var oldKey = Environment.GetEnvironmentVariable("CONFIGURITE_OLD_KEY")!;
                var newKey = Environment.GetEnvironmentVariable("CONFIGURITE_MASTER_KEY")!;

                using var rotator = new ConfiguriteKeyRotator(dbPath);
                var result = rotator.Rotate(oldKey, newKey);

                log.LogInformation("Rotated {Count} rows", result.RowsRotated);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Rotation failed; database unchanged.");
            }

            await Task.Delay(TimeSpan.FromDays(90), stoppingToken);
        }
    }
}
```

## Edge cases

| Scenario | Behaviour |
|---|---|
| No encrypted rows yet | Transaction still refreshes the salt. `RowsRotated = 0`. |
| Database has plaintext rows only and never had a salt | Throws `InvalidOperationException` ("nothing to rotate"). |
| Wrong old key | Throws `CryptographicException`; database unchanged. |
| Empty `oldMasterKey` or `newMasterKey` | Throws `ArgumentException`. |
| Same old + new key | Allowed — the salt is still rotated, ciphertexts change. |

## Combining with hot reload

A running application keeps the decryptor it built at start-up. After a rotation its reloads fail and it goes on serving the values it already has, even with `ReloadOnChange = true`. Point `ConfiguriteOptions.MasterKey` (or `CONFIGURITE_MASTER_KEY`) at the new key and restart the application.
