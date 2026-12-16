[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$assets = Get-Content (Join-Path $PSScriptRoot 'assets.sha256') -Encoding UTF8
foreach ($row in $assets) {
    if ($row -notmatch '^([a-f0-9]{64})  ([a-z0-9._/-]+)$' -or $Matches[2].Contains('..')) {
        throw "Invalid asset record: $row"
    }
    $expected = $Matches[1]
    $path = Join-Path $root $Matches[2]
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash -ne $expected) { throw "SHA256 mismatch: $path" }
}
Write-Output "Verified $($assets.Count) offline assets."
