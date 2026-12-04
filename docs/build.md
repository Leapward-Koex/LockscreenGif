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

The installer and app share version `3.<run / 65535 rounded down>.<run modulo 65535>`.
For example, run 42 is `3.0.42`. Epoch 3 sorts after older `2.1.N` installers,
and the rollover respects MSI and .NET version limits. Advance the epoch before
resetting the workflow counter. Counters above 16,776,959 fail explicitly.

Reruns keep their version and tag. The embedded informational version records
the commit and attempt, for example `3.0.42-ci+<commit>.attempt.2`. The release
job skips stale reruns after `master` advances. Local builds display
`3.0.0-local` plus the source revision supplied by the .NET SDK. Startup logs
and the Diagnostics footer show the informational version.

Run `./Tests/BuildVersion.Tests.ps1` to check version boundaries and reruns.
