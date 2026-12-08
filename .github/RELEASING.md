# XrmSync releases with FlightControl

This repository has one release stream. The other projects are implementation
libraries, tests, and samples, not independently released tools.

| Tool / NuGet package | Repository | Intended release branch | Tag prefix | Workflow |
| --- | --- | --- | --- | --- |
| XrmSync (`xrmsync`) | `context-and-oss/XrmSync` | `main` | `v` | `.github/workflows/release.yml` (Release to NuGet) |

The workflow follows FlightControl's authenticated
`examples/tool-workflows/single-tool-release.yml` example. Register the literal
prefix `v`, not the Actions filter `v*`.

## Release contract

- Merge the workflow changes into `main` before releasing. The validated tag
  supplies both the package version (after `v`) and the changelog annotation.
  No changelog heading or project version bump is required. Historical notes are
  preserved in `docs/archive/CHANGELOG.md` and never drive new releases.
- The build writes ignored `ReleaseMetadata.props` and `CHANGELOG.md` files from
  the validated version and annotation. The generated props supplies the version
  for restore/build/test/pack without editing tracked project files. The exact
  annotation bytes are embedded at the root of the `.nupkg` as `CHANGELOG.md`;
  an automatic post-pack check rejects missing/changed notes or a wrong package
  version before any publication. Notes remain plain file data, not MSBuild or
  PowerShell expressions. The GitHub Release uses the same annotation file.
- CI, manual, and local builds without release metadata use `0.0.0-dev` and clear
  stale generated release files; those development packages omit release notes.
  For local nonpublishing release checks, run
  `pwsh -File scripts/Build-Package.ps1 -Configuration Release -Version 1.2.3 -ReleaseNotesPath /path/to/tag-notes.md`.
  These explicit inputs must come from the validated tag; the old changelog-based
  version/bump script has been removed.
- FlightControl creates a **new annotated tag** at the reviewed commit, with the
  reviewed Markdown as its annotation. Supported versions are `v1.2.3` and
  `v1.2.3-preview.28` / `v1.2.3-rc.1`: SemVer without build metadata. Existing
  lightweight tags are historical only; do not move or replace them.
- New tag pushes fetch the tag object and full history and check out the tag's
  exact commit. Validation rejects lightweight tags, blank annotations, invalid
  versions, and disagreement with the push event or checkout. The annotation is
  written literally to `$RUNNER_TEMP/flightcontrol-release-notes.md`, never
  evaluated as shell input or replaced with commit/changelog/generated notes.
  FlightControl supplies unsigned tags; a PGP signature alone is not notes.
- Existing build, filtered tests, pack, artifact upload, and NuGet OIDC publishing
  run before the single GitHub Release creation step. Both `.nupkg` and `.snupkg`
  files, when present, remain release assets. Releases are published immediately
  using the existing tag and the Markdown file, with no draft, tag creation,
  retagging, or overwrite path. A failed NuGet push stops release creation.
- Prerelease packages continue to be published to NuGet. Versions with a suffix
  are marked GitHub prereleases and not latest; stable versions are normal
  releases. Set FlightControl's `includePrereleases` only if prerelease versions
  should also participate in release comparisons and documentation (the latest
  archived changelog calls `v1.0.1` the first stable release).
- Manual workflow dispatch is **always build/test/pack only**. It cannot publish
  NuGet packages or a GitHub Release. The old `dry_run=false` publishing path has
  been removed so publication always requires a validated newly pushed tag.
- A per-ref concurrency group prevents overlapping runs for the same tag. Only
  the publishing job receives Contents write and OIDC token write permissions;
  the workflow default is Contents read. Checkout does not persist credentials.
- FlightControl handles documentation after the release is published; this
  workflow does not call FlightControl or write documentation elsewhere. An
  existing GitHub Release makes creation fail, not update its body/assets. Inspect
  partial failures before rerunning; retry documentation in FlightControl if
  that was the only failing stage.

## Before a FlightControl system admin enables the tool

1. Install the FlightControl GitHub App on `context-and-oss/XrmSync`. Verify
   Contents read/write, Pull requests read, Actions read, and Metadata read are
   approved, and the connected releasing account has maintainer/admin access.
2. Verify `main` exists, Actions is enabled, and this workflow is active and
   present on `main`. Register `main`, prefix `v`, and this workflow for XrmSync.
3. Check organization/repository rulesets for `v*`: the releasing user **through
   the App** must be allowed to create annotated tag refs without a bypass that
   permits replacing existing tags. Check signature requirements: FlightControl's
   example creates unsigned annotated tags. Ensure restrictions do not block
   those tags or their Actions runs.
4. Confirm `NUGET_USER` and the NuGet trusted-publishing policy still allow this
   repository/workflow and tag push event. The existing workflow name, Windows
   runner, NuGet source, and OIDC login action are unchanged.
5. If public documentation is wanted, separately check the App's access to
   `context-and-sandbox/Ducktales`, its writer prompt, and permission for direct
   documentation commits on that repository's default branch. The tool workflow
   needs no Ducktales credentials.
6. Test the full contract in a disposable **test repository/feed**, with its own
   App installation and trusted-publishing configuration. Push valid stable and
   prerelease annotated tags and confirm exact commit/package version, literal
   release body, assets, published status, and FlightControl documentation.
   Push lightweight/blank tags and confirm no package/release publication;
   verify tag rules, repeat-release failure, and build-only manual dispatch.
   Do not run that publishing test against the production package.

## Offline checks

```bash
pwsh -NoProfile -File scripts/Test-ReleaseTag.ps1
bash -n .github/scripts/validate-release-tag.sh
actionlint
pwsh -NoProfile -File scripts/Test-ReleaseWorkflow.ps1
```

The tag tests use disposable local repositories. The PowerShell tests use
temporary release metadata files and package fixtures and a mocked `gh` function, so they cannot
publish. They cover stable/prerelease versions, literal Markdown, wrong prefixes
and versions, lightweight/blank tags, commit mismatches, packaged changelog/version mismatches,
release arguments/assets/flags, and CLI error propagation. The existing release
unit-test filter is `Category!=AssemblyAnalyzer`; analyzer fixtures still run
under the existing CI policy, not the release job.
