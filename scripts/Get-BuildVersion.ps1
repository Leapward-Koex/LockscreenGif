param(
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$RunNumber,
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$RunAttempt,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$Commit,
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = 'LockScreenGif/LockscreenGif.csproj'
$projectXml = [xml](Get-Content -Raw -LiteralPath (Join-Path $root $project))
$base = [version]$projectXml.SelectSingleNode('/Project/PropertyGroup/VersionPrefix').InnerText
# PRs consume workflow numbers. Anchor this series to its first published build tag.
$marker = git -C $root log --first-parent -1 --format=%H "-S<VersionPrefix>$base</VersionPrefix>" $Commit -- $project
if ($LASTEXITCODE -ne 0) { throw 'Could not read version history.' }
$firstRunNumber = $RunNumber
if ($marker) {
    $tags = git -C $root tag --contains $marker --merged $Commit --list 'build-*'
    if ($LASTEXITCODE -ne 0) { throw 'Could not read release tags.' }
    foreach ($tag in $tags) {
        if ($tag -match '^build-([0-9]+)$') {
            $firstRunNumber = [Math]::Min($firstRunNumber, [int]$Matches[1])
        }
    }
}
$offset = [long]$base.Build + $RunNumber - $firstRunNumber
$minor = $base.Minor + [long][Math]::Floor($offset / 65535)
if ($base.Major -gt 255 -or $minor -gt 255) { throw 'Build version exceeds the MSI version range.' }
$version = '{0}.{1}.{2}' -f $base.Major, $minor, ($offset % 65535)
$identity = [ordered]@{
    version = $version
    informational_version = "$version-ci+$($Commit.ToLowerInvariant()).attempt.$RunAttempt"
    tag = "build-$RunNumber"
}
if ($OutputPath) {
    $identity.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" } |
        Add-Content -LiteralPath $OutputPath -Encoding utf8
}
[pscustomobject]$identity
