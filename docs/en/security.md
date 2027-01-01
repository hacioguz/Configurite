# Security architecture

> Last reviewed: 2027-01-01 (Configurite 8.1 / 9.1 / 10.1 / 11.1)

This document is for security engineers, auditors, and operators evaluating Configurite for sensitive workloads.

## TL;DR

- **Algorithms**: AES-256-GCM (authenticated encryption) + PBKDF2-HMAC-SHA256 (600 000 iterations).
- **Per-database 32-byte salt** + **per-encryption 12-byte nonce**.
- Master key **never persists in the database**.
- Altered ciphertext, or ciphertext copied from another key or environment, throws on read (GCM tag).
- No known vulnerabilities in direct or transitive packages (`dotnet list package --vulnerable`, 2027-01-01); CI repeats the check on every run.

## Cryptographic primitives

| Layer | Choice | Standard | Why |
|---|---|---|---|
| Symmetric cipher | AES-256-GCM | NIST SP 800-38D | Authenticated encryption; FIPS-approved; native in .NET 8+ (`AesGcm`). |
| Key derivation | PBKDF2-HMAC-SHA256, 600 000 iter | RFC 8018 / OWASP | BCL-native (no third-party crypto deps); the count OWASP recommends. |
| Nonce | 12 bytes random | NIST SP 800-38D §8.2 | GCM standard; `RandomNumberGenerator.GetBytes` (CSPRNG). |
| Salt | 32 bytes random per database | OWASP recommendation | Stored unencrypted in `Metadata.EncryptionSalt`. |
| Auth tag | 16 bytes (default) | NIST SP 800-38D | GCM standard; full integrity guarantee. |

### Why not Argon2id?

Argon2id resists GPU attacks better, but the .NET BCL doesn't ship it and a third-party crypto package would widen the trust surface, so we use PBKDF2.

The iteration count only matters when the master key can be guessed. A random key of 32 characters or more, as recommended below, cannot be brute-forced. A memorable passphrase can, even at 600 000 iterations, and should not be used.

### Ciphertext layout

```
"v2:" + base64( nonce(12) ‖ ciphertext(n) ‖ tag(16) )
```

A truncated, tampered, or short payload throws `CryptographicException` on read — the provider surfaces this as a configuration load failure, not a missing value.

## Threat model

### Assets

| Asset | Sensitivity |
|---|---|
| Plaintext configuration values (especially secrets like ConnectionStrings, ApiKeys, Passwords) | High |
| The master key | Critical |
| The SQLite database file | Medium (encrypted secrets are useless without the master key) |
| The audit log | Medium (reveals operational metadata: who changed what when) |

### Trust boundaries

![Six trust boundaries around the application and the CLI, the two places that hold the master key](../images/trust-boundaries.en.svg)

*Only the application and the CLI hold the master key. Everything outside the dashed line is untrusted.*

| # | Boundary | What crosses it | What protects it today | What is still open |
|---|---|---|---|---|
| 1 | Browser → admin panel | Forms, revealed secrets | Antiforgery token on every write; output is HTML-encoded; revealing a value is audited | The panel has **no login of its own**. Without `RequireAuthorization` anyone who can reach it can read secrets. |
| 2 | Operator → CLI | Master key, plaintext values | `--master-key-file` and standard input keep the key out of the process list | `set` takes the **value** as an argument, so it is visible in the process list and shell history. CLI changes are **not written to the audit log**. |
| 3 | Process ↔ SQLite file | Rows, salt, audit log | AES-256-GCM, file permissions | Anyone who can write the file can change plain rows, delete rows and edit the audit log. |
| 4 | Process ↔ PostgreSQL | Same, over the network | Values are encrypted before they leave the process; the master key is never sent | Same as 3, for anyone with write access to the tables. TLS depends on your connection string: use `SSL Mode=VerifyFull`. |
| 5 | Release pipeline → your project | NuGet packages | Actions pinned to commits, package lock files, read-only CI token, CodeQL, Dependabot, one-hour NuGet key behind a manual approval, SBOM and signed provenance for each package | Nobody checks the provenance for you; see [how to verify](https://github.com/hacioguz/Configurite/blob/main/SECURITY.md#verifying-a-release). |
| 6 | Secret store → process | Master key | Resolver chain: environment, key file, vault | The key stays in process memory while the application runs. |

### Attacker capabilities — protected against

| Scenario | Mitigation |
|---|---|
| Attacker reads SQLite file from disk | Encrypted values useless without master key. |
| SQLite file leaked to backup tape, container image, or Git repo | Same — encryption-at-rest. |
| Attacker alters stored ciphertext (bit flip, truncation) | GCM tag verification fails on read; throws. |
| Attacker moves a ciphertext to another key or environment | The tag covers both; the value fails to decrypt (`v2:` values, see A2). |
| Attacker replaces an encrypted row with a plain one | Loading fails for keys listed in `RequireEncryptedKeys`. |
| Attacker restores a ciphertext from before the last key rotation | Rotation changes the salt, so the old value no longer decrypts. |
| Another site submits the admin forms through a signed-in administrator's browser (CSRF) | Writes without a valid antiforgery token get `400`. |
| Attacker looks for deleted or replaced values in the free space of the SQLite file | They are overwritten with zeros (`secure_delete`). Until the last connection closes, a copy can remain in the `-wal` file; backups keep theirs. |
| Attacker observes multiple encryptions of the same plaintext | Per-encryption random nonce — ciphertexts differ. |

### Attacker capabilities — NOT protected against

| Scenario | Recommendation |
|---|---|
| Attacker with write access puts back an older ciphertext of the same key | Limit write access; rotate after a secret changes. See A2. |
| Attacker with write access changes plain rows or deletes rows | Limit write access. See A3. |
| Master key read from the process environment (e.g. `/proc/<pid>/environ`) | Use a key file or a secret manager. |
| Attacker has both the database file **and** the master key | Use OS-level secret manager (Vault, KMS, Keychain) for the master key; never co-locate. |
| Memory dump of running process | OS-level hardening (memory protection, restricted ptrace, no swap of sensitive pages). |
| Compromised application binary | Code signing + supply-chain controls (Sigstore, signed nupkgs). |
| Side-channel attacks (timing, cache) on AES-GCM | Use AES-NI hardware (default on x64/arm64). |
| Master key brute force at the application | Use a high-entropy master key (≥ 32 chars random). |
| Audit log forgery by an attacker with write access | The audit log is in the same DB; there is no append-only / cryptographic chain. |

### Specific attack scenarios

#### A1: A developer accidentally commits `appsettings.db`

✅ **Mitigated**. Without the master key, ciphertexts are computationally infeasible to recover (AES-256 + PBKDF2 600 K iter on a fresh salt). Plain values (`AppName`, `Logging:LogLevel:Default`, etc.) are exposed by the schema — that's by design; only sensitive paths should be encrypted.

#### A2: Attacker moves a ciphertext to another key

✅ **Mitigated** for values in the `v2:` format. Without the master key, someone who can write to the database could copy the value of `Db:Password` into a key the application shows on a page. The key and environment are now part of what the tag verifies, so the copy fails to decrypt. Values written by older releases are not bound until `configurite rotate` runs once; after that no value in the old format can be read, and `RejectUnboundValues` reports one with a clear message.

What remains: an older value of the **same** key and environment can be put back until the next rotation.

#### A3: Attacker rewrites rows or replaces the whole database

⚠️ **Partial**. A secret can't be replaced with a plain value if its key is in `RequireEncryptedKeys`; this matters for connection strings, which could otherwise point to the attacker's server. Plain values, deleted rows and a whole older copy of the file are not detected. Give the application read-only access to the file and its folder if it doesn't use the admin panel, or compare a checksum from your deployment system; on PostgreSQL give the application a role that can only read.

#### A4: Master key rotation while the app is running

✅ **Atomic**. The rotator updates salt + every encrypted row inside one SQLite transaction. A crash mid-rotation rolls back fully — the app never observes a partial state. The write lock is taken before the first read, so a value being saved is not lost. Running applications need a restart to use the new key. There is no rotation tool for PostgreSQL yet.

#### A5: Audit log tampering

❌ **Open**. An attacker with DB write access can edit or truncate the audit log, and changes made with the CLI are not recorded at all. We document this; for high-assurance environments, ship audit entries to an external append-only log (e.g. via `IConfiguriteAuditLog` decorator that fans out to syslog/SIEM).

#### A6: Attacker gets into the release pipeline

⚠️ **Partial**. Third-party actions are pinned to commits we looked up, so moving a tag doesn't change what runs. Packages are checked against the hashes in `packages.lock.json`. The job that builds and tests can't publish; publishing waits for a person and uses a key that expires after an hour. Each package gets an SBOM and a signed statement naming the repository, commit and workflow it came from, so a package built elsewhere can't pass as ours to anyone who checks. Someone who takes over a maintainer's GitHub account can still approve their own release, and its statement will be valid.

## Operational guidance

### Master key handling

| ❌ Don't | ✅ Do |
|---|---|
| Bake the key into a Docker image. | Inject via runtime env or mount a key file with `chmod 600`. |
| Commit `~/.configurite/master.key` to Git. | Store outside the repo; sync via secret manager. |
| Reuse the same key across environments. | One key per environment; rotate on the same cadence as TLS certs. |
| Use short or memorable keys. | ≥ 32 chars random (`openssl rand -base64 24`). |

### Backup & restore

The values in a backup stay encrypted. While the application runs, don't copy the `.db` file alone: the latest changes may still be in the `-wal` file. Use `sqlite3 appsettings.db ".backup 'backup.db'"` or stop the application first. To restore on a new machine, you also need the master key. **Document the recovery procedure** — losing the key is equivalent to losing the data.

### Log scrubbing

Log infrastructure should never log decrypted values. The provider does not log plaintext. If you log `IConfiguration["ConnectionStrings:Default"]` in your own code, that's on you.

### Production checklist

- [ ] Master key managed by a secret store (Vault/KMS/Keychain), not env var on the host.
- [ ] `Configurite.AdminUI` mounted behind `RequireAuthorization` with role-based policy.
- [ ] `configurite rotate` was run after the upgrade and `RejectUnboundValues` is on.
- [ ] `RequireEncryptedKeys` lists every secret.
- [ ] Only the people and services that change configuration can write to the database. The application itself only reads, unless it hosts the admin panel.
- [ ] PostgreSQL connections use `SSL Mode=VerifyFull`.
- [ ] Audit log retention policy defined.
- [ ] Master key rotation cadence documented (we recommend ≤ 90 days).
- [ ] Backups tested with a full restore + decrypt drill.
- [ ] CI pipeline runs `dotnet list package --vulnerable` (we do — see `.github/workflows/ci.yml`).

## Reporting a vulnerability

Please use GitHub Security Advisories on the repository. Coordinated-disclosure window: 90 days from acknowledgement.

## Audit log

We maintain a CHANGELOG of security-relevant changes:

| Version | Date | Change |
|---|---|---|
| 8.0.1 / 9.0.1 / 10.0.1 | 2026-05 | First public release, with atomic key rotation and the audit log (not append-only). |
| 8.1 / 9.1 / 10.1 / 11.1 | 2027-01 | Admin UI forms require an antiforgery token (CSRF). Updating a global key no longer leaves the old value in the database; existing duplicates are removed on upgrade. Revealing a value is audited. The CLI reads keys from a file or standard input. Per-environment export refuses environment names containing path separators. CodeQL and Dependabot, package lock files, pinned CI actions, short-lived NuGet keys, SBOMs and signed build provenance. Encrypted values are bound to their key and environment (`v2:` format), use 600 000 PBKDF2 iterations, and can be made mandatory with `RequireEncryptedKeys`. Older releases cannot read the new format. |

A full security review by an independent party is **not** in scope yet. We will publish such reviews here when they happen.
