# CLI tool

The `configurite` command-line tool wraps every operation a developer needs against a Configurite database — useful for CI scripts, ops runbooks, and ad-hoc inspection.

## Install

```bash
dotnet tool install -g Configurite.Cli
```

Run `configurite --help` to see the full reference.

## Commands

| Command | Purpose |
|---|---|
| `init <db>` | Create the schema in `<db>`. |
| `migrate <db> <json-or-dir> [opts]` | Migrate `appsettings*.json` files. |
| `rotate <db> --old-file <path> --new-file <path>` | Atomic master-key rotation. |
| `get <db> <key> [--env <name>]` | Read a single value (decrypts if needed). |
| `set <db> <key> <value> [opts]` | Insert or update a value. |
| `list <db> [--env <name>] [--reveal]` | List rows. `--reveal` decrypts encrypted values. |
| `delete <db> <key> [--env <name>]` | Remove a row. |

## Common options

| Option | Applies to | Description |
|---|---|---|
| `--env <name>` | get/set/list/delete | Environment scope (`Development`, `Production`, …). |
| `--encrypt` | set | Encrypts the new value. |
| `--encrypt <pattern>` | migrate | Glob pattern; matched keys are encrypted. Repeatable. |
| `--master-key-file <path>` | any encryption-aware command | Read the master key from a file, or from standard input with `-`. Overrides `CONFIGURITE_MASTER_KEY`. |
| `--old-file <path>`, `--new-file <path>` | rotate | Same, for the old and the new key. |
| `--master-key`, `--old`, `--new <key>` | as above | Key on the command line. Works, but prints a warning. |
| `--no-overwrite` | migrate | Preserve existing rows. |
| `--reveal` | list | Decrypt encrypted values for display. |

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | Generic error |
| 2 | Bad arguments / unknown command |
| 3 | File not found |
| 4 | Master-key resolution failed (no encryption available) |
| 5 | Key not found in `get` / `delete` |

## Examples

```bash
# Bootstrap a fresh database from existing JSON files.
configurite migrate ./appsettings.db ./config-folder \
    --encrypt "ConnectionStrings:*" --encrypt "*:Password" --encrypt "*:ApiKey"

# Add or update an encrypted secret.
configurite set ./appsettings.db Auth:ApiKey "$(pass show api/prod)" --encrypt

# Read a value.
configurite get ./appsettings.db ConnectionStrings:Default --env Production

# Inspect the database (encrypted values stay opaque without --reveal).
configurite list ./appsettings.db
configurite list ./appsettings.db --env Development --reveal

# Rotate the master key. CI-friendly: one transaction, atomic.
configurite rotate ./appsettings.db --old-file ./old.key --new-file ./new.key

# Or straight from a password manager: old key on the first line, new key on the second.
{ pass show configurite/old; pass show configurite/new; } \
    | configurite rotate ./appsettings.db --old-file - --new-file -

# Remove a stale entry.
configurite delete ./appsettings.db OldFlag --env Development
```

## Keep keys off the command line

Anything typed as an argument is visible to other users through `ps` and stays in the shell history. Pass keys with the `-file` options, the environment variable or the key file instead. The same applies to the value given to `set --encrypt`; for sensitive values prefer `migrate --encrypt` with a file you delete afterwards, or the admin UI.

## Master-key resolution

The CLI honours the same fallback chain as the library:

1. `--master-key-file <path>` or `--master-key <key>` option.
2. `CONFIGURITE_MASTER_KEY` environment variable.
3. `~/.configurite/master.key` file.

Commands that don't touch encrypted values (`init`, `migrate` without `--encrypt`, plain `set`/`get`, `list` without `--reveal`, `delete`) never look up a master key.
