param(
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$RunNumber,
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$RunAttempt,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$Commit,
    [string]$OutputPath,
    [switch]$Preview,
    [version]$VersionPrefix,
    [datetimeoffset]$PreviewCutoff
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$VersionPrefix) {
    $project = [xml](Get-Content -Raw -LiteralPath "$root/LockScreenGif/LockscreenGif.csproj")
    $VersionPrefix = [version]$project.SelectSingleNode('/Project/PropertyGroup/VersionPrefix').InnerText
}
function ConvertTo-BuildNumber([version]$Version) {
    # .NET assembly components stop at 65534; MSI major and minor stop at 255.
    if ($Version.Major -gt 255 -or $Version.Minor -gt 255 -or $Version.Build -lt 0 -or $Version.Build -ge 65535 -or $Version.Revision -ne -1) {
        throw "Invalid three-part MSI version: $Version"
    }
    return ([long]$Version.Major * 256 + $Version.Minor) * 65535 + $Version.Build
}

# Release assets record the version actually installed, including builds published before version prefixes.
# Reading only earlier run numbers keeps a rerun independent of tags published since the original run.
if ($Preview -and !$PSBoundParameters.ContainsKey('PreviewCutoff')) {
    $created = gh api "repos/{owner}/{repo}/actions/runs/$env:GITHUB_RUN_ID" --jq '.created_at'
    if ($LASTEXITCODE -ne 0 -or !$created) { throw 'Could not read the original start time for this preview run.' }
    $PreviewCutoff = [datetimeoffset]$created
}
$tags = git -C $root tag --list 'build-*' --sort=-version:refname
if ($LASTEXITCODE -ne 0) { throw 'Could not read release tags.' }
$previousRun = 0
$previousNumber = 0L
foreach ($tag in $tags) {
    if ($tag -notmatch '^build-(\d+)$' -or [long]$Matches[1] -ge $RunNumber) { continue }
    $tagRun = [int]$Matches[1]
    $metadata = gh release view $tag --json assets,publishedAt,isDraft
    if ($LASTEXITCODE -ne 0) { throw "Could not read the published MSI for $tag." }
    $release = $metadata | ConvertFrom-Json
    if ($release.isDraft) { continue }
    # A lower-numbered master run can publish while a PR is still running. Its release must
    # stay out of the original preview and all of its retries, even when they share a timestamp.
    if ($Preview -and [datetimeoffset]$release.publishedAt -ge $PreviewCutoff) { continue }
    $previousRun = $tagRun
    $packages = @($release.assets.name -match '^LockscreenGif-(\d+\.\d+\.\d+)-x64\.msi$')
    if ($packages.Count -ne 1) { throw "Expected one versioned MSI asset on $tag." }
    $previousVersion = [version]($packages[0] -replace '^LockscreenGif-|(-x64\.msi)$', '')
    $previousNumber = ConvertTo-BuildNumber $previousVersion
    break
}
$floor = ConvertTo-BuildNumber $VersionPrefix
$next = $previousNumber + ($RunNumber - $previousRun)
if (!$Preview) {
    $next = [Math]::Max($floor, $next)
}
if ($next -ge 256L * 256 * 65535) { throw 'Build version exceeds the MSI version range.' }
$major = [long][Math]::Floor($next / (256 * 65535))
$minor = [long][Math]::Floor($next / 65535) % 256
$version = '{0}.{1}.{2}' -f $major, $minor, ($next % 65535)

# Advanced Installer otherwise regenerates a different product code for every SetVersion invocation.
# Preserve the checked-in release identity and give each preview its own repeatable product code.
$installer = [xml](Get-Content -Raw -LiteralPath "$root/Installer/LockscreenGif.aip")
$installerVersion = $installer.SelectSingleNode("//ROW[@Property='ProductVersion']").Value
$productCode = $installer.SelectSingleNode("//ROW[@Property='ProductCode']").Value.Trim().Split(':')[1]
$channel = if ($Preview) { 'preview' } else { 'ci' }
if ($Preview -or $version -ne $installerVersion) {
    $family = $installer.SelectSingleNode("//ROW[@Property='UpgradeCode']").Value
    $key = "$family/$channel/$version/$RunNumber"
    $hash = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($key))
    $productCode = [guid]::new([byte[]]$hash[0..15]).ToString('B').ToUpperInvariant()
}
$identity = [ordered]@{
    version = $version
    informational_version = "$version-$channel+$($Commit.ToLowerInvariant()).attempt.$RunAttempt"
    tag = "build-$RunNumber"
    product_code = $productCode
}
if ($OutputPath) {
    $identity.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" } |
        Add-Content -LiteralPath $OutputPath -Encoding utf8
}
[pscustomobject]$identity
