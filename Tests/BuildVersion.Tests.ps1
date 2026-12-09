$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '../scripts/Get-BuildVersion.ps1'
$sha = '0123456789abcdef0123456789abcdef01234567'

# These fixtures represent existing Git tags and the MSI assets actually attached to their releases.
# Tests never write a tag or call GitHub.
$releaseAssets = @{}
$releaseDates = @{}
$runCreatedAt = '2026-01-03T15:00:00Z'
function git {
    $global:LASTEXITCODE = 0
    if ($args -notcontains 'tag' -or $args -notcontains '--sort=-version:refname') { throw "Unexpected git command: $args" }
    'build-unrelated'
    $releaseAssets.Keys | Sort-Object { [int]($_ -replace '^build-', '') } -Descending
}
function gh {
    $global:LASTEXITCODE = 0
    if ($args[0] -eq 'api' -and $args -contains '.created_at') { return $runCreatedAt }
    if ($args[0] -ne 'release' -or $args[1] -ne 'view') { throw "Unexpected gh command: $args" }
    $tag = $args[2]
    @{publishedAt=$releaseDates[$tag]; isDraft=$false; assets=@($releaseAssets[$tag] | ForEach-Object { @{name=$_} })} | ConvertTo-Json -Depth 3
}
function Add-Release([int]$Run, [string]$Version, [string]$PublishedAt = '2026-01-02T12:00:00Z') {
    $releaseAssets["build-$Run"] = @("LockscreenGif-$Version-x64.msi", "LockscreenGif-$Version-win-x64.zip", 'SHA256SUMS')
    $releaseDates["build-$Run"] = $PublishedAt
}
function Require($Result, [string]$Message) {
    if (!$Result) { throw $Message }
}
function Assert-Rejected([scriptblock]$Action) {
    try { & $Action | Out-Null }
    catch { return }
    throw "Expected failure: $Action"
}
function Build([int]$Run, [string]$Prefix = '3.1.0', [switch]$Preview, [int]$Attempt = 1) {
    & $script -RunNumber $Run -VersionPrefix $Prefix -Preview:$Preview -RunAttempt $Attempt -Commit $sha
}

Require ((Build 1).version -eq '3.1.0') 'An empty release history must start at the app version.'
Require (([version](Build 1 -Preview).version) -lt [version]'3.1.0') 'The first preview must upgrade to the public MSI.'
Add-Release 69 '3.0.69'
$firstPreview = Build 70 -Preview
$secondPreview = Build 71 -Preview
$public = Build 72
Require ($firstPreview.version -eq '3.0.70' -and $secondPreview.version -eq '3.0.71') 'Concurrent PRs need distinct, ordered MSI versions.'
Require ($public.version -eq '3.1.0') 'The first public release of 3.1 must install as 3.1.0.'
Require ($firstPreview.product_code -ne $secondPreview.product_code -and $secondPreview.product_code -ne $public.product_code) 'Product codes must distinguish upgrade packages.'
Require ($public.product_code -eq '{8C4DB37A-7B1F-4D63-8B75-9D35FE19A2B0}') 'The first public MSI must preserve the installer project identity.'
Require ((Build 71 -Preview -Attempt 2).product_code -eq $secondPreview.product_code) 'Reruns must preserve the MSI product code.'
Require ($firstPreview.informational_version -eq "3.0.70-preview+$sha.attempt.1") 'Missing preview identity.'

# A lower run number can finish later than this PR. Retrying the PR still uses the same visible history.
$racingPreview = Build 73 -Preview
Add-Release 72 $public.version $runCreatedAt
$retriedPreview = Build 73 -Preview -Attempt 2
Require ($retriedPreview.version -eq $racingPreview.version -and $retriedPreview.product_code -eq $racingPreview.product_code) 'A late public release changed an existing preview identity.'

# The previously shipped numeric version takes precedence over an overlapping source prefix.
Add-Release 72 $public.version
Add-Release 75 '3.1.3'
Require ((Build 76 '3.1.1').version -eq '3.1.4') 'A patch prefix change must not ship a downgrade from 3.1.3.'
$adjacentPreview = Build 76 '3.1.4' -Preview
$adjacentPublic = Build 77 '3.1.4'
Require ($adjacentPreview.version -eq '3.1.4' -and $adjacentPublic.version -eq '3.1.5') 'Reserve a later public upgrade when the prefix is adjacent to the previous MSI.'
Add-Release 77 $adjacentPublic.version
Require ((Build 76 '3.1.4' -Preview -Attempt 2).version -eq $adjacentPreview.version) 'Later releases must not change an earlier run.'
Require ((Build 72 -Attempt 2).informational_version -eq "3.1.0-ci+$sha.attempt.2") 'Reruns must preserve the version and identify the new attempt.'

Add-Release 81 '3.1.65534'
Require ((Build 82).version -eq '3.2.0') 'Patch rollover must respect the assembly version limit.'
Add-Release 82 '3.255.65534'
Require ((Build 83).version -eq '4.0.0') 'Minor rollover must respect the MSI version limit.'
Add-Release 83 '255.255.65534'
Assert-Rejected { Build 84 }
Assert-Rejected { Build 0 }
Assert-Rejected { Build 71 '3.256.0' }
Add-Release 84 '3.1.6'
$releaseAssets['build-84'] = @('SHA256SUMS', 'app.zip')
Assert-Rejected { Build 85 }
$releaseAssets['build-84'] = @('LockscreenGif-3.1.9-x64.msi', 'LockscreenGif-3.1.10-x64.msi')
Assert-Rejected { Build 85 }

$output = Join-Path ([IO.Path]::GetTempPath()) ("build-version-" + [guid]::NewGuid() + '.txt')
try {
    & $script -RunNumber 72 -RunAttempt 3 -Commit $sha -OutputPath $output | Out-Null
    $lines = Get-Content $output
    Require ($lines.Count -eq 4 -and $lines -contains 'version=3.1.0' -and $lines -contains 'tag=build-72' -and $lines -contains "product_code=$($public.product_code)") 'Incorrect GitHub outputs.'
} finally {
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output }
}
Write-Host 'Build version, MSI upgrade ordering, and rerun identity checks passed.'
