<#
.SYNOPSIS
Runs the WinUI language and layout checks in disposable, offline Windows Sandbox desktops.
.PARAMETER SkipPublish
Reuse a build published with LocalizationUITests=true to out\localization-ui\app.
.PARAMETER TimeoutSeconds
Maximum time for each fresh guest to finish both the layout checks and a second launch.
.PARAMETER TextScalePercent
Windows accessibility text sizes to check. Each size uses its own disposable account.
.PARAMETER KeepFailedSandbox
Keep the last guest open after a failure so its native UI can be inspected.
.EXAMPLE
.\scripts\Test-LocalizationUI.ps1 -TextScalePercent 100,125
.NOTES
Requires Windows Sandbox and its wsb command-line tool. UTF-8 measurement logs and startup
results remain under out\localization-ui. The host's language and text size are unchanged.
#>
[CmdletBinding()]
param(
    [switch]$SkipPublish,
    [switch]$KeepFailedSandbox,
    [ValidateRange(30,3600)][int]$TimeoutSeconds = 600,
    [ValidateRange(100,225)][int[]]$TextScalePercent = @(100,125)
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$run = Join-Path $root 'out\localization-ui'
$app = Join-Path $run 'app'
if (!$SkipPublish) {
    dotnet publish "$root\LockScreenGif\LockscreenGif.csproj" -r win-x64 --self-contained true -c Release -p:Platform=x64 -p:LocalizationUITests=true -p:PublishReadyToRun=false -o $app
    if ($LASTEXITCODE) { throw 'Test app publish failed.' }
}
if (!(Test-Path "$app\LockscreenGif.exe")) { throw 'Missing UI test build.' }
foreach ($helper in 'RunUI.cmd','RunStandardUser.ps1','SetTextScale.ps1') {
    Copy-Item "$root\Tests\Localization.UI\$helper" "$app\$helper" -Force
}

function Get-SandboxIds {
    $response = wsb list --raw | ConvertFrom-Json
    if ($LASTEXITCODE) { throw 'Unable to enumerate Windows Sandbox environments.' }
    @($response.WindowsSandboxEnvironments | ForEach-Object { if ($_.Id) { $_.Id } })
}

$failures = @()
foreach ($percent in $TextScalePercent) {
    $unique = [guid]::NewGuid().ToString('N')
    $marker = "owner-$unique.txt"
    $results = Join-Path $run "$percent-$unique"
    New-Item -ItemType Directory -Path $results | Out-Null
    Set-Content -LiteralPath "$results\$marker" -Value $unique
    $configFile = Join-Path $results 'Localization.wsb'
    $inputPath = [Security.SecurityElement]::Escape($app)
    $outputPath = [Security.SecurityElement]::Escape($results)
    @"
<Configuration>
  <Networking>Disable</Networking>
  <vGPU>Disable</vGPU>
  <MemoryInMB>8192</MemoryInMB>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MappedFolders>
    <MappedFolder><HostFolder>$inputPath</HostFolder><SandboxFolder>C:\Input</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$outputPath</HostFolder><SandboxFolder>C:\Results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>cmd.exe /d /c C:\Input\RunUI.cmd $percent</Command></LogonCommand>
</Configuration>
"@ | Set-Content -LiteralPath $configFile -Encoding utf8
    Write-Host "Sandbox output at $percent% text scale is in $results"
    $before = @(Get-SandboxIds)
    $keepGuest = $false
    try {
        # The classic launcher signs in to an interactive desktop and runs LogonCommand.
        Start-Process WindowsSandbox.exe -ArgumentList ('"{0}"' -f $configFile) -WindowStyle Hidden
        $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
        while (!(Test-Path "$results\finished.txt") -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 2 }
        foreach ($name in 'startup.log','startup-exception.txt','standard-user-error.txt','measurements.log') {
            if (Test-Path "$results\$name") { Get-Content -LiteralPath "$results\$name" }
        }
        foreach ($name in 'finished.txt','result.txt','restart.txt') {
            if (!(Test-Path "$results\$name") -or (Get-Content -LiteralPath "$results\$name" -Raw).Trim() -ne 'PASS') {
                throw "Sandbox did not pass $name at $percent% text scale. See $results"
            }
        }
        $expectedScale = ($percent / 100.0).ToString('0.##', [cultureinfo]::InvariantCulture)
        $log = Get-Content -LiteralPath "$results\measurements.log" -Raw
        $scalePattern = [regex]::Escape($expectedScale).Replace('\.', '[.,]')
        if ($log -notmatch ('Windows text scale ' + $scalePattern + '(?:\r?\n|$)')) {
            throw "WinUI did not report the requested $percent% Windows text scale. See $results"
        }
    }
    catch {
        $failures += $_.Exception.Message
        $keepGuest = $KeepFailedSandbox -and $percent -eq $TextScalePercent[-1]
    }
    finally {
        # Only touch this script's guest, even when another user starts a sandbox concurrently.
        foreach ($id in @(Get-SandboxIds | Where-Object { $_ -notin $before })) {
            $probe = wsb exec --id $id --run-as System --command "cmd.exe /d /c if not exist C:\Results\$marker exit /b 1" --raw 2>$null | Out-String
            try { $match = $probe | ConvertFrom-Json } catch { continue }
            if ($keepGuest -and $null -ne $match -and $match.ExitCode -eq 0) {
                Write-Host "Retaining failed guest $id. When finished, run wsb stop --id $id"
                continue
            }
            if ($null -ne $match -and $match.ExitCode -eq 0) { wsb stop --id $id | Out-Null }
        }
        Get-CimInstance Win32_Process -Filter "Name='WindowsSandboxRemoteSession.exe'" |
            Where-Object { !$keepGuest -and $_.CommandLine -and $_.CommandLine.IndexOf($configFile, [StringComparison]::OrdinalIgnoreCase) -ge 0 } |
            ForEach-Object { Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }
    }
}
if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }
