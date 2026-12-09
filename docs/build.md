# Build and package

Build on Windows with the SDK selected by [global.json](../global.json). The
[Windows build workflow](../.github/workflows/dotnet-desktop.yml) shows the
MSBuild setup and release packaging steps.

## Publish and validate

Run these commands from the repository root.

```powershell
dotnet publish LockScreenGif/LockscreenGif.csproj -c Release -p:PublishProfile=FolderProfile.pubxml
pwsh -NoProfile -File scripts/Test-PrivilegedPackaging.ps1
pwsh -NoProfile -File Tests/ReleasePackaging.Tests.ps1
```

The folder profile publishes to `artifacts/app`. The checks require PowerShell 7
and validate the privileged helper, native runtime and provenance, and MSI
payload inventory.

Build `DefaultBuild` from [the installer project](../Installer/LockscreenGif.aip)
using Advanced Installer 23.3. Set its numeric product version to match the app.

## Automated prereleases

Builds use .NET 10 LTS and Windows .NET reference package `10.0.26100.87`. The
installer accepts Windows build 26100 or later.

Successful `master` builds publish a `build-<workflow run number>` GitHub
prerelease with an x64 MSI, app ZIP, checksums, and a commit changelog. Pull
requests build and test with read-only permissions. Only the `master` release
job can publish.

CI reads the numeric version from the previous published MSI's filename on
GitHub. Each workflow run advances the installer version by the difference in
run numbers. Public builds also apply the app project's `VersionPrefix` as a
minimum. For example, after build 69 ships `3.0.69`, PR builds 70 and 71 get
`3.0.70` and `3.0.71`. Public build 72 ships `3.1.0` and upgrades either
preview. If a previous MSI has already reached `3.1.3`, a subsequent build
with a source prefix of `3.1.1` advances to at least `3.1.4`.

Preview builds include releases published before their workflow run was created.
This keeps retries reproducible when a master build finishes during PR testing.
Each package uses a repeatable ProductCode for its version, run and channel.
Windows Installer uses the same UpgradeCode for preview and public packages.

Retries of previews and published releases keep their version and tag. A failed
public build that has never shipped uses the latest earlier release on retry so
it can upgrade that installation. The embedded informational version records
the commit and attempt, for example `3.1.0-ci+<commit>.attempt.2`. The release
job skips stale reruns after `master` advances. Local builds display
`3.1.0-local` plus the source revision supplied by the .NET SDK. Startup logs
and the Diagnostics footer show the informational version.

Run `./Tests/BuildVersion.Tests.ps1` to check version boundaries and reruns.
