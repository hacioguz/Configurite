# Contributing to Configurite

**English** | [Türkçe](CONTRIBUTING.tr.md)

Thanks for the interest! Configurite is small and the bar for contributions is "make it better and don't make it weirder".

## Quick start

```bash
git clone https://github.com/hacioguz/configurite.git
cd configurite
dotnet build Configurite.slnx
dotnet test tests/Configurite.Tests/Configurite.Tests.csproj
```

You'll need .NET 8, 9, 10, and 11 SDKs installed; `global.json` names the exact one.

## Code expectations

- **Bilingual XML doc comments** on every public/internal type and member, in the format:
  ```csharp
  /// <summary>
  /// EN: One-line English description.
  /// TR: Tek satırlık Türkçe açıklama.
  /// </summary>
  ```
- `dotnet format Configurite.slnx --verify-no-changes --severity warn` must pass.
- New tests for new behaviour — we run on net8/9/10/11, so don't break any TFM.
- PostgreSQL tests are skipped unless `CONFIGURITE_TEST_POSTGRES` holds a connection string to a server you can create schemas on. CI runs them against PostgreSQL 17.
- Conventional commits (`feat:`, `fix:`, `docs:`, `perf:`, etc.).

`README.md` also goes into the NuGet packages. nuget.org shows HTML as plain text and drops relative links, so use Markdown and full addresses there.

Documents have separate English and Turkish files; when you change one, update the other. Drawings are SVG files in `docs/images/`, one per language (`name.en.svg`, `name.tr.svg`).

## Versioning

We follow **TFM-major versioning** — the package major mirrors the .NET target. See [`docs/en/versioning.md`](docs/en/versioning.md). Don't bump versions in PRs; releases are tag-driven.

## Pull requests

1. Fork, branch off `main`.
2. Run the test matrix locally (`dotnet test --framework net8.0` etc.).
3. Open the PR against `main`. CI runs the full 3 OS × 4 TFM matrix.
4. Answer the security questions in the template. They follow the threat model in [`docs/en/security.md`](docs/en/security.md).
5. One reviewer approval + green CI → merge.

## Forking the repo / setting up your own deployment

If you fork this repo and want CI + Pages + Releases to work on your fork,
two manual one-time setups are required (GitHub's `GITHUB_TOKEN` is too
restricted to do these automatically):

### 1. GitHub Pages (for the docs site)

```bash
# A) UI step:  Settings → Pages → Source: "GitHub Actions"
# B) CLI step (creates the Pages site object — UI alone is insufficient):
gh api repos/<your-username>/<your-repo>/pages -X POST -F build_type=workflow
```

Without step B, `pages.yml` fails with `Get Pages site failed: Not Found`.

### 2. NuGet publishing (for the release workflow)

No NuGet API key is stored in the repository. `release.yml` proves its GitHub identity to
nuget.org and gets a key that is valid for one hour
([trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)).

![A tag starts the build, which writes the SBOMs; a person approves; the publish job signs the provenance, gets a one-hour key and the packages go out](docs/images/release-pipeline.en.svg)

*The build cannot publish, and publishing does not start without your approval.*

1. **GitHub**: Settings → Environments → New environment → `nuget`. Add yourself under
   *Required reviewers*, and under *Deployment branches and tags* allow only the tag pattern `v*`.
2. **nuget.org**: your username → Trusted Publishing → add a policy with your GitHub owner and
   repository, workflow file `release.yml`, environment `nuget`.
3. **GitHub**: Settings → Secrets and variables → Actions → Variables → `NUGET_USER` = the
   nuget.org user name that created the policy (not the e-mail address).

Every release then waits for your approval before anything reaches nuget.org. Without
`NUGET_USER` the packages are still built, but the nuget.org push is skipped with a `::warning::`.

### 3. SBOM and provenance

Nothing to set up. `scripts/pack-all.sh` calls `scripts/make-sbom.py`, which writes an SBOM next to
each package from its `packages.lock.json`. For the CLI, which carries its dependencies inside, it also
compares the list with the package and stops if they differ. Python 3.9 or later is enough.

After your approval the publish job signs one provenance statement for all packages and SBOMs. If
signing fails, nothing is pushed. The signature goes into the public Sigstore log, with the repository
name, commit and workflow in it. [`SECURITY.md`](SECURITY.md#verifying-a-release) explains how to verify.

## Release checklist

For maintainers. Copy it into an issue for each release. The examples use 5.0 for all four lines.

**Before the tag**

- [ ] CI is green on the exact commit you will tag, including the PostgreSQL job. The release workflow doesn't run those tests.
- [ ] No open CodeQL, Dependabot or secret scanning alert, or a written reason why it can wait.
- [ ] The security answers in the merged pull requests are settled.
- [ ] `docs/en/security.md` and `docs/tr/security.md` match the code: threat model, change table, review date.
- [ ] The supported versions in `SECURITY.md` and `SECURITY.tr.md` are right.
- [ ] Release notes say what breaks, what to do when upgrading, and which security fixes are in. Notes you write yourself (`docs/release-notes/v5.0.md`) replace the generated ones, so include the verify command.
- [ ] `scripts/pack-all.sh --minor 5 --patch 0` gives 16 packages and 16 SBOMs.

**Tag**

The first number is ignored when all lines are released: `v11.5.0` also produces 8.5.0, 9.5.0 and 10.5.0. For a single line add a suffix, such as `v8.5.1-net8`.

```bash
git tag v11.5.0 <commit>
```

```bash
git push origin v11.5.0
```

**Before you approve**

- [ ] You started this release, and the run shows the tag and commit you expect.
- [ ] The test and pack job is green. In its `release` artifact the versions, the package count and the SBOMs are right.

**After publishing**

- [ ] `gh attestation verify` succeeds on a file downloaded from the GitHub Release ([how](SECURITY.md#verifying-a-release)).
- [ ] The new CLI installs from nuget.org and reads a database written by the previous release.
- [ ] If the release fixes a vulnerability, its GitHub Security Advisory is published with the fixed versions.

**If something goes wrong**

- A push failed halfway: choose *Re-run failed jobs*, not *Re-run all jobs*. A full re-run builds new files, while nuget.org keeps the ones it already has, and the GitHub Release would no longer match.
- A bad package is out: nuget.org doesn't let you replace or delete it. Unlist it, fix the problem and release a new patch. Don't move the tag.

## Dependencies and lock files

Each project has a `packages.lock.json` that pins every package, including indirect ones, with its
content hash. CI restores with `--locked-mode` and stops if anything differs. After you change a
package version, run `dotnet restore Configurite.slnx` and commit the changed lock files.

GitHub Actions are pinned to full commit SHAs with the version in a comment. To update one, change
both; CI rejects an action that is pinned only to a tag.

## Security checks

| Check | Where | When |
|---|---|---|
| Known vulnerabilities in packages | `ci.yml` | every push and pull request |
| Security flaws in the code and workflows (CodeQL) | `codeql.yml` | every push and pull request, and weekly |
| Package and action updates (Dependabot) | `dependabot.yml` | weekly; security updates at once |
| Leaked keys and passwords (secret scanning) | repository settings | every push |

Dependabot doesn't propose a new major version for `Microsoft.*` and `Npgsql`, because those follow the target framework. It also doesn't update the PostgreSQL image in `ci.yml`; change that by hand.

Three things are switched on in the repository settings, under Settings → Advanced Security:

1. **Dependabot alerts** and **Dependabot security updates**.
2. **Secret Protection**, including **Push protection**, which stops a push that contains a known kind of key.
3. CodeQL **default setup** has to stay *off*, otherwise GitHub refuses the results of `codeql.yml`.

If a real key is ever pushed, replace the key first. Removing it from the history doesn't make it secret again.

## Reporting bugs

Use **GitHub Issues**. Template will guide you through the basics: repro, expected vs actual, environment.

## Reporting security vulnerabilities

See [`SECURITY.md`](SECURITY.md). **Do not open public issues for security**.

## Code of conduct

Be kind. Assume good faith. Disagree on the merits, not the person. We follow the [Contributor Covenant](https://www.contributor-covenant.org/) by default — formal `CODE_OF_CONDUCT.md` lands when the community is large enough to need one.
