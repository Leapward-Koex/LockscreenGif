$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '../scripts/Get-BuildVersion.ps1'
$sha = '0123456789abcdef0123456789abcdef01234567'
# Model the release history supplied by Git without creating tags in the checkout.
$publishedTags = @()
function git {
    $global:LASTEXITCODE = 0
    if ($args -contains 'log') { return $sha }
    if ($args -contains 'tag' -and $args -contains '--contains' -and $args -contains '--merged') { return $publishedTags }
    throw "Unexpected git command: $args"
}
$firstRelease = & $script -RunNumber 70 -RunAttempt 1 -Commit $sha
if ($firstRelease.version -ne '3.1.0') { throw 'First release must use the app version prefix.' }
$publishedTags = @('build-104', 'build-70', 'build-not-numeric')
foreach ($case in @(
    @{ Run = 70; Expected = '3.1.0' },
    @{ Run = 73; Expected = '3.1.3' },
    @{ Run = 65604; Expected = '3.1.65534' },
    @{ Run = 65605; Expected = '3.2.0' },
    @{ Run = 16711494; Expected = '3.255.65534' }
)) {
    $first = & $script -RunNumber $case.Run -RunAttempt 1 -Commit $sha
    $rerun = & $script -RunNumber $case.Run -RunAttempt 2 -Commit $sha
    if ($first.version -ne $case.Expected) { throw "Wrong version for $($case.Run)" }
    if ($first.version -ne $rerun.version -or $first.tag -ne $rerun.tag) { throw 'Rerun changed package identity' }
    if ($first.informational_version -eq $rerun.informational_version) { throw 'Attempt missing from identity' }
    if ($first.informational_version -ne "$($case.Expected)-ci+$sha.attempt.1") { throw 'Incorrect source identity' }
}
foreach ($invalid in @(0, -1, 16711495)) {
    $rejected = $false
    try { & $script -RunNumber $invalid -RunAttempt 1 -Commit $sha | Out-Null }
    catch { $rejected = $true }
    if (!$rejected) { throw "Accepted out-of-range counter $invalid" }
}
$output = Join-Path ([IO.Path]::GetTempPath()) ("build-version-" + [guid]::NewGuid() + '.txt')
try {
    & $script -RunNumber 73 -RunAttempt 3 -Commit $sha -OutputPath $output | Out-Null
    $lines = Get-Content $output
    if ($lines.Count -ne 3 -or $lines[0] -ne 'version=3.1.3' -or $lines[2] -ne 'tag=build-73') { throw 'Incorrect GitHub outputs' }
} finally {
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output }
}
Write-Host 'Build version checks passed.'
