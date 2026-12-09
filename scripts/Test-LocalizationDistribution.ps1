# Test the Release publish through both end-user distribution formats in a fresh offline Windows Sandbox.
[CmdletBinding(DefaultParameterSetName='Build')]
param(
    [Parameter(ParameterSetName='Build')][switch]$PrepareOnly,
    [Parameter(Mandatory,ParameterSetName='Prepared')][string]$PreparedRun,
    [string]$DotnetRuntime,
    [ValidateRange(60,3600)][int]$TimeoutSeconds = 900
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$DotnetRuntime) { $DotnetRuntime = Join-Path $root 'out/promo-sandbox/input/dotnet' }
if (!(Test-Path "$DotnetRuntime/shared/Microsoft.NETCore.App/10.*")) { throw 'Supply an offline x64 .NET 10 runtime folder using -DotnetRuntime.' }
$DotnetRuntime = (Resolve-Path $DotnetRuntime).Path
if ($PreparedRun) {
    $run = (Resolve-Path $PreparedRun).Path
} else {
    $run = Join-Path $root ("out/localization-distribution/" + [guid]::NewGuid().ToString('N'))
    $inputFolder = New-Item -ItemType Directory -Path "$run/input"
    $staging = New-Item -ItemType Directory -Path "$run/installer"
    $publish = (Resolve-Path "$root/artifacts/app").Path
    $exe = Get-Item "$publish/LockscreenGif.exe"
    $version = '{0}.{1}.{2}' -f $exe.VersionInfo.FileMajorPart,$exe.VersionInfo.FileMinorPart,$exe.VersionInfo.FileBuildPart
    $cli = Get-Item "${env:ProgramFiles(x86)}/Caphyon/Advanced Installer 23.3/bin/x86/AdvancedInstaller.com"
    [xml]$project = Get-Content "$root/Installer/LockscreenGif.aip" -Raw
    # Build a private copy; keep the real installer project, output and compiler cache intact.
    foreach ($attribute in $project.SelectNodes("//@*[starts-with(., '..\artifacts\app\')]")) {
        $attribute.Value = (Resolve-Path (Join-Path "$root/Installer" $attribute.Value)).Path
    }
    $aip = Join-Path $staging.FullName 'LockscreenGif.aip'
    $project.Save($aip)
    & $cli.FullName /edit $aip /SetVersion $version
    if ($LASTEXITCODE) { throw "Setting the staged MSI version failed ($LASTEXITCODE)." }
    & $cli.FullName /build $aip -buildslist DefaultBuild
    if ($LASTEXITCODE) { throw "Building the staged MSI failed ($LASTEXITCODE)." }
    $msis = @(Get-ChildItem -LiteralPath $staging -Recurse -Filter '*.msi')
    if ($msis.Count -ne 1) { throw 'Expected one MSI in the private installer output.' }
    Copy-Item $msis[0].FullName "$inputFolder/app.msi"
    # Same archive root and compressor used by the release job.
    Compress-Archive -Path "$publish/*" -DestinationPath "$inputFolder/app.zip"
    $strings = "$root/LockScreenGif/Strings"
    [xml]$english = Get-Content -Raw -Encoding utf8 "$strings/en-us/Resources.resw"
    $languages = Get-Content -Raw -Encoding utf8 "$strings/languages.json" | ConvertFrom-Json
    $expected = foreach ($language in $languages) {
        $record = [ordered]@{ tag=$language.tag; nativeName=$language.nativeName }
        $translations = if ($language.tag -ne 'en-US') { Get-Content -Raw -Encoding utf8 "$strings/Translations/$($language.tag).json" | ConvertFrom-Json }
        foreach ($key in 'ShellUI_Settings','SettingsUI_Language','Main_ChooseHeading') {
            $record[$key] = if ($translations) { $translations.$key.text } else { $english.SelectSingleNode("//data[@name='$key']/value").InnerText }
        }
        [pscustomobject]$record
    }
    [pscustomobject]@{ hash=(Get-FileHash "$publish/LockscreenGif.dll").Hash; expected=$expected } |
        ConvertTo-Json -Depth 4 | Set-Content "$inputFolder/expected.json" -Encoding utf8
    Write-Host "Release $version package input: $run"
    if ($PrepareOnly) { return }
}
$inputFolder = (Resolve-Path "$run/input").Path
$id = [guid]::NewGuid().ToString('N')
$results = New-Item -ItemType Directory -Path "$run/results-$id"
$helper = (Resolve-Path "$root/Tests/Localization.Distribution").Path
$marker = "owner-$id.txt"
Set-Content "$results/$marker" $id
$configFile = Join-Path $results.FullName 'Distribution.wsb'
$mapped = foreach ($entry in @(@($inputFolder,'Packages','true'),@($DotnetRuntime,'Runtime','true'),@($helper,'Driver','true'),@($results.FullName,'Results','false'))) {
    $hostPath = [Security.SecurityElement]::Escape($entry[0])
    "<MappedFolder><HostFolder>$hostPath</HostFolder><SandboxFolder>C:\$($entry[1])</SandboxFolder><ReadOnly>$($entry[2])</ReadOnly></MappedFolder>"
}
@"
<Configuration>
  <Networking>Disable</Networking><vGPU>Disable</vGPU><MemoryInMB>4096</MemoryInMB>
  <AudioInput>Disable</AudioInput><VideoInput>Disable</VideoInput><ClipboardRedirection>Disable</ClipboardRedirection>
  <MappedFolders>$($mapped -join '')</MappedFolders>
  <LogonCommand><Command>powershell.exe -STA -NoProfile -ExecutionPolicy Bypass -File C:\Driver\Test-InstalledApp.ps1</Command></LogonCommand>
</Configuration>
"@ | Set-Content $configFile -Encoding utf8
function Get-GuestIds {
    $inventory = wsb list --raw | ConvertFrom-Json
    if ($LASTEXITCODE) { throw 'Unable to list Windows Sandbox instances.' }
    @($inventory.WindowsSandboxEnvironments | ForEach-Object { if ($_.Id) { $_.Id } })
}
$before = @(Get-GuestIds)
try {
    Write-Host "Sandbox report: $results"
    Start-Process WindowsSandbox.exe -ArgumentList ('"{0}"' -f $configFile) -WindowStyle Hidden
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while (!(Test-Path "$results/finished.txt") -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 2 }
    if (Test-Path "$results/checks.log") { Get-Content -Encoding utf8 "$results/checks.log" }
    if (!(Test-Path "$results/finished.txt") -or (Get-Content "$results/finished.txt" -Raw).Trim() -ne 'PASS') {
        throw "Offline release acceptance failed. See $results"
    }
} finally {
    foreach ($guest in @(Get-GuestIds | Where-Object { $_ -notin $before })) {
        $raw = wsb exec --id $guest --run-as System --command "cmd.exe /d /c if not exist C:\Results\$marker exit /b 1" --raw 2>$null | Out-String
        try { $probe = $raw | ConvertFrom-Json } catch { continue }
        if ($null -ne $probe -and $probe.ExitCode -eq 0) { wsb stop --id $guest | Out-Null }
    }
    Get-CimInstance Win32_Process -Filter "Name='WindowsSandboxRemoteSession.exe'" |
        Where-Object { $_.CommandLine -and $_.CommandLine.IndexOf($configFile,[StringComparison]::OrdinalIgnoreCase) -ge 0 } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }
}
