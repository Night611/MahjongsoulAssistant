<#
.SYNOPSIS
    Compile the Windows client and optionally run local checks.
.EXAMPLE
    .\Build.ps1 -Verify -VerifyMortal -VerifyYolo
#>
[CmdletBinding()]
param(
    [switch] $Verify,
    [switch] $VerifyWindow,
    [switch] $VerifyYolo,
    [switch] $VerifyMortal,
    [switch] $Preview,
    [string] $CallSample,
    [string] $RulesSample,
    [string] $MobileSample,
    [string] $MobileLiveSample,
    [string] $MobileMeldSample,
    [string] $MobileKanSample,
    [ValidateCount(2, 2)]
    [string[]] $MobileRoundSamples,
    [ValidateCount(3, 3)]
    [string[]] $MobileScoreSamples,
    [string] $MeldCorpus
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    $compiler = Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'Windows .NET Framework C# compiler was not found.'
}

$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File |
    Select-Object -ExpandProperty FullName
$model = Join-Path $PSScriptRoot 'assets\tile-model.tsv'
$scoreGlyphs = Join-Path $PSScriptRoot 'assets\score-glyphs.tsv'
$runtime = Join-Path $PSScriptRoot 'assets\onnx-runtime'
$mortalEncoder = Join-Path $PSScriptRoot 'models\mortal-s42\native\bin\win-x64\riichi_encoder.dll'
$standard = Get-ChildItem -Path (Join-Path $env:windir 'Microsoft.NET\assembly\GAC_MSIL\netstandard\*\netstandard.dll') -File |
    Select-Object -First 1 -ExpandProperty FullName
if (-not $standard) { throw '.NET Framework 4.8 is required to build the ONNX detector.' }
$executable = Join-Path $PSScriptRoot 'MahjongAssistant.exe'
$compilerArguments = @('/nologo', '/codepage:65001', '/optimize+', '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll', "/r:$standard", "/r:$runtime\Microsoft.ML.OnnxRuntime.dll",
    "/resource:$model,MahjongAssistant.TileModel", "/resource:$scoreGlyphs,MahjongAssistant.ScoreGlyphs")

& $compiler @compilerArguments /target:winexe "/out:$executable" /main:MahjongAssistant.Program @sources
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }
if (Test-Path -LiteralPath $mortalEncoder -PathType Leaf) {
    Copy-Item -LiteralPath $mortalEncoder -Destination $PSScriptRoot -Force
}
Write-Output $executable

if ($Verify -or $VerifyWindow -or $VerifyYolo -or $VerifyMortal -or $Preview -or $CallSample -or $RulesSample -or $MobileSample -or $MobileLiveSample -or $MobileMeldSample -or $MobileKanSample -or $MobileRoundSamples -or $MobileScoreSamples -or $MeldCorpus) {
    $buildDirectory = Join-Path $PSScriptRoot 'build'
    [void][IO.Directory]::CreateDirectory($buildDirectory)
    $verifier = Join-Path $buildDirectory 'Verify.exe'
    $verifyRuntime = Join-Path $buildDirectory 'assets\onnx-runtime'
    [void][IO.Directory]::CreateDirectory($verifyRuntime)
    Get-ChildItem -LiteralPath $runtime -Filter '*.dll' -File | Copy-Item -Destination $verifyRuntime -Force
    if (Test-Path -LiteralPath $mortalEncoder -PathType Leaf) {
        Copy-Item -LiteralPath $mortalEncoder -Destination $buildDirectory -Force
    }
    Copy-Item -LiteralPath "$executable.config" -Destination "$verifier.config" -Force
    $testSources = 'tests\Verify.cs', 'tests\PromptChecks.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }
    & $compiler @compilerArguments /target:exe "/out:$verifier" /main:MahjongAssistant.Verify @sources @testSources
    if ($LASTEXITCODE -ne 0) { throw "Verification build failed ($LASTEXITCODE)." }
    $checks = @($PSScriptRoot)
    if ($VerifyWindow) { $checks += '--window' }
    if ($VerifyYolo) { $checks += '--yolo' }
    if ($VerifyMortal) { $checks += '--mortal' }
    if ($Preview) { $checks += '--preview' }
    if ($CallSample) { $checks += @('--call-sample', (Resolve-Path -LiteralPath $CallSample).Path) }
    if ($RulesSample) { $checks += @('--rules-sample', (Resolve-Path -LiteralPath $RulesSample).Path) }
    if ($MobileSample) { $checks += @('--mobile-sample', (Resolve-Path -LiteralPath $MobileSample).Path) }
    if ($MobileLiveSample) { $checks += @('--mobile-live-sample', (Resolve-Path -LiteralPath $MobileLiveSample).Path) }
    if ($MobileMeldSample) { $checks += @('--mobile-meld-sample', (Resolve-Path -LiteralPath $MobileMeldSample).Path) }
    if ($MobileKanSample) { $checks += @('--mobile-kan-sample', (Resolve-Path -LiteralPath $MobileKanSample).Path) }
    if ($MobileRoundSamples) { $checks += @('--mobile-round-samples') + (Resolve-Path -LiteralPath $MobileRoundSamples).Path }
    if ($MobileScoreSamples) { $checks += @('--mobile-score-samples') + (Resolve-Path -LiteralPath $MobileScoreSamples).Path }
    if ($MeldCorpus) { $checks += @('--meld-corpus', (Resolve-Path -LiteralPath $MeldCorpus).Path) }
    & $verifier @checks
    if ($LASTEXITCODE -ne 0) { throw "Verification failed ($LASTEXITCODE)." }
}
