# Encryption model

## Algorithm

| Layer | Choice | Rationale |
|---|---|---|
| Cipher | **AES-256-GCM** | Authenticated encryption — tampering throws on decrypt. Native `AesGcm` in .NET 8. |
| KDF | **PBKDF2-HMAC-SHA256** | BCL-native (no third-party deps). |
| Iterations | **600 000** | What OWASP recommends for PBKDF2-HMAC-SHA256. Values from older releases use 200 000. |
| Per-DB salt | **32 bytes** random | Stored unencrypted in `Metadata.EncryptionSalt`. |
| Per-value nonce | **12 bytes** random | Identical plaintexts never produce identical ciphertexts. |
| Auth tag | **16 bytes** | GCM standard. |

## On-disk layout (per encrypted value)

![The master key and the salt give the data key; AES-256-GCM encrypts the value, ties it to its row, and the result is stored as nonce, ciphertext and tag](../images/encryption.en.svg)

*The nonce and the salt are not secret. Only the master key is.*

```
"v2:" + base64( nonce(12) ‖ ciphertext(n) ‖ tag(16) )
```

A row in the `Configuration` table:

| Column | Encrypted value | Plain value |
|---|---|---|
| `Key` | `ConnectionStrings:Default` | `AppName` |
| `Value` | `v2:dhO+FTdRdGm…` | `Configurite Demo` |
| `IsEncrypted` | `1` | `0` |

## Bound to its row

The tag also covers the key name and the environment. A value encrypted for `Db:Password` in `Production` decrypts only there. Copied to another key or environment it throws `CryptographicException`. Letter case of the key doesn't matter; the environment has to match exactly.

Consequences:

- Don't copy encrypted values between rows with SQL. Use `configurite set --encrypt`.
- Putting back an **older value of the same row** is still possible until the next rotation.

### Upgrading from an older release

Older releases wrote values without the `v2:` prefix and without this binding. They stay readable. Releases before this one cannot read `v2:` values, so upgrade every application and the CLI that use a database together, then:

1. Check that the encrypted rows are what you expect (`configurite list <db> --reveal`, then again with `--env` for each environment). Rotation binds each value to the row it is in at that moment.
2. Run `configurite rotate`. Every value is rewritten in the new format.
3. Set `RejectUnboundValues = true`.

```csharp
builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
    opts.RejectUnboundValues = true;
    opts.RequireEncryptedKeys.Add("ConnectionStrings:*");
    opts.RequireEncryptedKeys.Add("*:Password");
});
```

`RequireEncryptedKeys` lists keys that must never be stored in plain text. If one is, loading fails at start-up; during a hot reload the application keeps the last good values and logs the error.

## Master-key resolution

```text
ConfiguriteOptions.MasterKey  ──►  CONFIGURITE_MASTER_KEY env  ──►  ~/.configurite/master.key
```

If a row has `IsEncrypted = 1` but the resolver returns nothing, `Load()` throws an `InvalidOperationException` describing the available sources.

## Key rotation

1. Decrypt with the old key (load configuration normally).
2. Read each `IsEncrypted = 1` row.
3. Re-encrypt with the new key + a freshly generated salt.
4. Replace `Metadata.EncryptionSalt` and rewrite the row.

`ConfiguriteKeyRotator` and `configurite rotate` do all of this in one step; see [Key rotation](key-rotation.md).

## Threat model

Configurite **does** protect against:

- An attacker who reads the SQLite file from disk (backup tape, leaked container image, lost laptop).
- A misconfigured Git push that leaks the database (no plaintext to grep for).
- Changed bytes in an encrypted value, or a value copied from another key or environment.

Configurite **does not** protect against:

- An attacker with both the database file and the master key.
- An attacker who can write to the database and changes plain values, deletes rows or puts back an older value of the same key; see [Security architecture](security.md).
- Memory dumps of the running process.
- A compromised application binary substituting the encryptor.

Combine Configurite with OS-level secret stores (Vault, KMS, Keychain) for defence in depth.
