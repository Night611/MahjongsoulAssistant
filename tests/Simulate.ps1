[CmdletBinding()]
param(
    [int] $Seeds = 4,
    [long] $FirstSeed = 20261211,
    [switch] $Smoke,
    [string[]] $Policies = @('Efficiency', 'Value', 'Aggressive', 'Balanced', 'Cautious'),
    [string] $RunName = 'round1'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework C# compiler was not found.' }
$standard = Get-ChildItem -Path (Join-Path $env:windir 'Microsoft.NET\assembly\GAC_MSIL\netstandard\*\netstandard.dll') -File |
    Select-Object -First 1 -ExpandProperty FullName
if (-not $standard) { throw '.NET Framework 4.8 is required.' }
$sources = Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' -File | Select-Object -ExpandProperty FullName
$model = Join-Path $root 'assets\tile-model.tsv'
$scoreGlyphs = Join-Path $root 'assets\score-glyphs.tsv'
$runtimeSource = Join-Path $root 'assets\onnx-runtime'
$simulator = Join-Path $PSScriptRoot 'Simulate.cs'
$outDir = Join-Path $root 'build\simulation'
[void][IO.Directory]::CreateDirectory($outDir)
$exe = Join-Path $outDir 'Simulate.exe'
& $compiler /nologo /optimize+ /codepage:65001 /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll "/r:$standard" `
    "/r:$runtimeSource\Microsoft.ML.OnnxRuntime.dll" "/resource:$model,MahjongAssistant.TileModel" "/resource:$scoreGlyphs,MahjongAssistant.ScoreGlyphs" `
    /target:exe "/out:$exe" /main:MahjongAssistant.Simulate @sources $simulator
if ($LASTEXITCODE -ne 0) { throw "Simulation build failed ($LASTEXITCODE)." }
Copy-Item -LiteralPath (Join-Path $root 'MahjongAssistant.exe.config') -Destination "$exe.config" -Force
$runtime = Join-Path $outDir 'assets\onnx-runtime'
[void][IO.Directory]::CreateDirectory($runtime)
Get-ChildItem -LiteralPath $runtimeSource -Filter '*.dll' -File | Copy-Item -Destination $runtime -Force
if ($Smoke) { $Seeds = 2 }
& $exe $root $Seeds $FirstSeed ($Policies -join ',') $RunName
if ($LASTEXITCODE -ne 0) { throw "Simulation failed ($LASTEXITCODE)." }
