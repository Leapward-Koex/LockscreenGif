# Offline release acceptance

From a Windows 11 build machine with Advanced Installer 23.3, Windows Sandbox
and a fresh Release publish in `artifacts/app`, run the following in PowerShell 7.

```powershell
./scripts/Test-LocalizationDistribution.ps1 -DotnetRuntime C:/local/dotnet-x64
```

The runtime folder must contain `dotnet.exe`, `host/fxr` and
`shared/Microsoft.NETCore.App/10.*`. The script also accepts the repository's
local promo-sandbox runtime when available. Run one interactive Sandbox test at
a time on the host. The default timeout allows for Windows Installer's offline
signature check on a clean Windows profile.

The script builds the installer from a private copy of the release project and
creates the ZIP using the release workflow's archive layout. Package input and
per-run results are in `out/localization-distribution/<run>/`. Use
`-PrepareOnly` to build the packages, then `-PreparedRun <run directory>` to
rerun the same packages in a fresh guest with the current UI Automation driver.

The guest sets German first in its Windows language list, installs the MSI,
selects each native name through Settings and inspects the visible navigation,
picker header and stored language. It checks the first accessible home heading
on launch and restart. With the saved preference locked at launch, the driver
opens Settings, dismisses the language menu with Escape, and opens and closes it
again. Each step must preserve the file. It then confirms English with Enter
in the installed app and with a mouse click in the extracted app. Both choices
must survive a restart.
It repeats the checks from the extracted ZIP after
uninstalling the MSI and moving the guest's saved preference aside. Both runs
verify the installed application's assembly hash against the publish. Each
guest has networking disabled. The host profile supplies no app preferences.

`checks.log` records observations, `install.log` and `uninstall.log` are
Windows Installer logs, and `finished.txt` gives the overall result. Use
`scripts/Test-LocalizationUI.ps1` for the separate layout and clipping tests.
