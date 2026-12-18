[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& "$PSScriptRoot\Verify-Assets.ps1"
& "$root\Build.ps1" -Verify -VerifyMortal -VerifyYolo
$staging = Join-Path $root ("build\portable-" + [Guid]::NewGuid().ToString("N"))
$dest = Join-Path $staging 'MahjongAssistant'
[void][IO.Directory]::CreateDirectory($dest)
foreach ($file in @('MahjongAssistant.exe','MahjongAssistant.exe.config','riichi_encoder.dll',
    'README.md','CHANGELOG.md','LICENSE','assets/RUST-NOTICES.txt','BUILD-MODELS.md','assets/THIRD-PARTY-NOTICES.txt','assets/onnx-runtime',
    'models/blue-river/blue-river.onnx','models/mortal-s42/weights/s42-inference.onnx',
    'models/mortal-s42/weights/LICENSE-APACHE','models/mortal-s42/LICENSE','models/mortal-s42/model-identity.json')) {
    $target = Join-Path $dest $file
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $target -Recurse
}
if (Get-ChildItem -LiteralPath $dest -Recurse -Force -File | Where-Object { $_.Extension -match '^\.(png|jpe?g|webp|gif|bmp|heic|avif)$' }) {
    throw 'Unexpected image in Windows package'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $staging 'MahjongAssistant-Windows-x64-v0.14.0.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($dest, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
Write-Output $zip

