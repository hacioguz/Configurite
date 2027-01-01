# Security Policy

**English** | [Türkçe](SECURITY.tr.md)

## Supported versions

| Line | Status |
|---|---|
| `Configurite 11.x` (`net11.0`) | ✅ Active |
| `Configurite 10.x` (`net10.0`) | ✅ Active (LTS) |
| `Configurite 9.x` (`net9.0`) | ⚠️ Configurite fixes only — .NET 9 left Microsoft support on 2026-11-10 |
| `Configurite 8.x` (`net8.0`) | ⚠️ Configurite fixes only — .NET 8 left Microsoft support on 2026-11-10 |
| Earlier | ❌ Not supported |

The 8.x and 9.x lines still receive Configurite fixes, but the runtime under them no longer gets security patches from Microsoft. Plan a move to .NET 10 or 11.

## Reporting a vulnerability

**Please do NOT open a public GitHub issue for security vulnerabilities.**

Instead, use **GitHub Security Advisories** on this repository:

1. Go to the **Security** tab.
2. Click **Report a vulnerability**.
3. Fill out the form. We'll be notified privately.

You can expect:

- Acknowledgement within **72 hours**.
- A coordinated-disclosure window of up to **90 days** from acknowledgement.
- Credit (or anonymity, if you prefer) once a fix ships.

## Verifying a release

Releases made with the current pipeline carry two extra things on their
[GitHub Release](https://github.com/hacioguz/Configurite/releases) page:

- **SBOM** (`Configurite.11.1.0.cdx.json`): every package inside or behind that package, with exact
  versions, in CycloneDX format. When a vulnerability is announced in a dependency, it tells you
  whether you are affected. Most scanners can read it. It doesn't list the licenses of dependencies.
- **Provenance**: a signed statement of which repository, commit and workflow produced the file.

To check a downloaded file, use the [GitHub CLI](https://cli.github.com/):

```bash
gh attestation verify Configurite.11.1.0.nupkg --repo hacioguz/Configurite --signer-workflow hacioguz/Configurite/.github/workflows/release.yml
```

Use the file from the GitHub Release. nuget.org adds its own signature to every package, which
changes the file, so the same package downloaded from nuget.org doesn't match the statement.

The SBOM records the SHA-256 of its package and is covered by the same statement. Its versions are the
ones we built and tested with. For the libraries, your own project may resolve newer ones.

## More

For broader context on Configurite's security architecture, threat model,
and operational guidance, read [`docs/en/security.md`](docs/en/security.md).
