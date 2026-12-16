[CmdletBinding()]
param(
    [ValidateRange(1, 100000)] [int] $Seeds = 4,
    [long] $FirstSeed = 20310000,
    [string[]] $Policies = @('UnifiedLate'),
    [ValidatePattern('^[a-zA-Z0-9_-]+$')] [string] $RunName = 'smoke',
    [ValidateRange(1, 32)] [int] $Workers = 4,
    [ValidateSet('fast', 'guarded', 'mixed', 'exact')] [string] $OpponentProfile = 'fast',
    [ValidateSet('Hanchan', 'Tonpu')] [string] $Format = 'Hanchan',
    [switch] $RulesOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The .NET Framework C# compiler was not found.' }

$engine = @('Mahjong.cs', 'YakuRules.cs', 'YakuPlanner.cs', 'CallAdvisor.cs', 'DrawProjection.cs', 'DiscardStrategy.cs', 'MatchPosition.cs', 'OpponentModel.cs') |
    ForEach-Object { Join-Path (Join-Path $root 'src') $_ }
$simulation = Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'Hanchan*.cs' -File | Select-Object -ExpandProperty FullName
$runnerDirectory = Join-Path $root 'build\hanchan\.runner'
[void][IO.Directory]::CreateDirectory($runnerDirectory)
$executable = Join-Path $runnerDirectory ("Hanchan-$RunName.exe")
& $compiler /nologo /optimize+ /codepage:65001 /r:System.Drawing.dll /target:exe /main:MahjongAssistant.Hanchan `
    "/out:$executable" @engine @simulation
if ($LASTEXITCODE -ne 0) { throw "Hanchan build failed ($LASTEXITCODE)." }

& $executable --test
if ($LASTEXITCODE -ne 0) { throw "Hanchan rule verification failed ($LASTEXITCODE)." }

if (-not $RulesOnly) {
    & $executable $root $Seeds $FirstSeed ($Policies -join ',') $RunName $Workers $OpponentProfile $Format
    if ($LASTEXITCODE -ne 0) { throw "Hanchan experiment failed ($LASTEXITCODE)." }
}
