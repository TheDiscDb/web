#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $SpecRepository,
    [switch] $Refresh
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$spec = (Resolve-Path -LiteralPath $SpecRepository).Path
$destination = Join-Path $PSScriptRoot '..\code\TheDiscDb.OpticalDiscManifest\Schema'
$sourceSchema = Join-Path $spec 'schemas\v1\optical-disc-manifest.schema.json'
$bundle = Join-Path $destination 'optical-disc-manifest-v1.schema.json'
$pinFile = Join-Path $destination 'source.json'
$revision = & git -C $spec rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve the specification revision.' }
$changes = & git -C $spec status --porcelain -- schemas specification tests examples
if ($LASTEXITCODE -ne 0 -or $changes) { throw 'Commit specification changes before pinning/checking them.' }
$digest = (Get-FileHash -LiteralPath $sourceSchema -Algorithm SHA256).Hash.ToLowerInvariant()
$files = [ordered]@{ 'optical-disc-manifest-v1.schema.json' = $sourceSchema }
foreach ($group in @('tests\valid', 'tests\invalid', 'examples')) {
    foreach ($file in Get-ChildItem (Join-Path $spec $group) -File -Recurse -Filter '*.json') {
        $relative = [IO.Path]::GetRelativePath($spec, $file.FullName)
        $files["Conformance\$relative"] = $file.FullName
    }
}
if ($Refresh) {
    foreach ($entry in $files.GetEnumerator()) {
        $target = Join-Path $destination $entry.Key
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        Copy-Item -LiteralPath $entry.Value -Destination $target
    }
    [ordered]@{
        repository = 'TheDiscDb/optical-disc-manifest'
        revision = $revision
        schemaPath = 'schemas/v1/optical-disc-manifest.schema.json'
        sha256 = $digest
    } | ConvertTo-Json | Set-Content -LiteralPath $pinFile -Encoding utf8
}
$pin = Get-Content -LiteralPath $pinFile -Raw | ConvertFrom-Json
if ($pin.repository -ne 'TheDiscDb/optical-disc-manifest' -or
    $pin.schemaPath -ne 'schemas/v1/optical-disc-manifest.schema.json' -or
    $pin.revision -ne $revision -or $pin.sha256 -ne $digest) {
    throw 'The canonical revision/digest differs from the bundled pin. Review the change, then use -Refresh.'
}
foreach ($entry in $files.GetEnumerator()) {
    $target = Join-Path $destination $entry.Key
    if (!(Test-Path -LiteralPath $target -PathType Leaf) -or
        (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath $entry.Value -Algorithm SHA256).Hash) {
        throw "ODM contract drift: $($entry.Key)"
    }
}
$expected = @($files.Keys | Where-Object { $_ -like 'Conformance\*' } |
    ForEach-Object { $_.Replace('\', '/') } | Sort-Object)
$actual = @(Get-ChildItem (Join-Path $destination 'Conformance') -File -Recurse -Filter '*.json' |
    ForEach-Object { [IO.Path]::GetRelativePath($destination, $_.FullName).Replace('\', '/') } | Sort-Object)
if (@(Compare-Object $expected $actual).Count -gt 0) {
    throw 'Bundled conformance fixtures differ from the canonical fixture set; remove stale files explicitly.'
}
Write-Host "ODM schema and fixtures match $revision ($digest)."
