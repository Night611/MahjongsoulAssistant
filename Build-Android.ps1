<#
.SYNOPSIS
    Build and verify a universal APK for ARM, ARM64, x86 and x64.
.DESCRIPTION
    Set RIICHI_TOOLCHAIN to use a local SDK bundle. The verified package
    is copied to build\MahjongAssistant-Universal.apk.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$mapped = $null
try {
    # AAPT2 on Windows needs an ASCII path for the application, SDK, and resources.
    if ($root -match '[^\x00-\x7F]') {
        $letter = 'Z', 'Y', 'X', 'W', 'V', 'U', 'T' | Where-Object { -not (Test-Path -LiteralPath ('{0}:\' -f $_)) } | Select-Object -First 1
        if (-not $letter) { throw '为 Android 打包临时映射工作区需要一个空闲盘符。' }
        $drive = '{0}:' -f $letter
        & subst.exe $drive $root
        if ($LASTEXITCODE -ne 0) { throw '无法为 Android 打包映射 ASCII 工作区路径。' }
        $mapped = $drive
        $root = $drive + '\'
    }

    $toolchain = Join-Path $root 'build\android-toolchain'
    if ($env:RIICHI_TOOLCHAIN) { $toolchain = $env:RIICHI_TOOLCHAIN }
    $dotnet = Join-Path $toolchain 'dotnet\dotnet.exe'
    $project = Join-Path $root 'android\MahjongAssistant.Android.csproj'
    $abis = 'arm64-v8a', 'armeabi-v7a', 'x86', 'x86_64'
    foreach ($abi in $abis) {
        if (!(Test-Path -LiteralPath "$root\models\mortal-s42\native\bin\$abi\libriichi_encoder.so")) {
            throw "Missing Mortal encoder for $abi."
        }
    }
    $arguments = @('build', $project, '-c', $Configuration, '--disable-build-servers', '-p:UseSharedCompilation=false', '--verbosity', 'minimal')
    if (Test-Path -LiteralPath $dotnet) {
        $env:DOTNET_CLI_HOME = Join-Path $toolchain 'cli'
        $env:NUGET_PACKAGES = Join-Path $toolchain 'packages'
        $env:ANDROID_USER_HOME = Join-Path $toolchain 'android-user'
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        $env:DOTNET_NOLOGO = '1'
        $keyStore = Join-Path $toolchain 'debug.keystore'
        if (-not (Test-Path -LiteralPath $keyStore)) {
            $keyTool = Join-Path $toolchain 'jdk\bin\keytool.exe'
            & $keyTool -genkeypair -keystore $keyStore -storetype JKS -storepass android -keypass android `
                -alias androiddebugkey -keyalg RSA -keysize 2048 -validity 10000 -dname 'CN=Android Debug, O=Android, C=US'
            if ($LASTEXITCODE -ne 0) { throw '无法生成本地测试签名。' }
        }
        $arguments += @("-p:AndroidSdkDirectory=$toolchain\sdk", "-p:JavaSdkDirectory=$toolchain\jdk",
            "-p:MavenCacheDirectory=$toolchain\maven", '-p:AndroidKeyStore=True', "-p:AndroidSigningKeyStore=$keyStore",
            '-p:AndroidSigningKeyAlias=androiddebugkey', '-p:AndroidSigningKeyPass=android', '-p:AndroidSigningStorePass=android',
            "-p:RestoreSources=$env:NUGET_PACKAGES")
    } else {
        $dotnet = (Get-Command dotnet -ErrorAction Stop).Source
    }
    & $dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "Android APK build failed ($LASTEXITCODE)." }

    $apkPath = Join-Path $root "android\bin\$Configuration\net10.0-android36.0\local.riichi.assistant-Signed.apk"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($apkPath)
    try {
        $required = @('assets/blue-river.onnx', 'assets/s42-inference.onnx')
        foreach ($abi in $abis) {
            $required += "lib/$abi/libriichi_encoder.so", "lib/$abi/libonnxruntime.so"
        }
        foreach ($entry in $required) {
            if (!$archive.GetEntry($entry).Length) { throw "Missing APK entry $entry" }
        }
        foreach ($asset in $archive.Entries) {
            if ($asset.FullName -match '^assets/.*\.(png|jpe?g|webp|gif|bmp|heic|avif)$') {
                throw "Unexpected image in APK assets: $($asset.FullName)"
            }
        }
    } finally { $archive.Dispose() }
    [void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'build'))
    $output = Join-Path $PSScriptRoot 'build\MahjongAssistant-Universal.apk'
    Copy-Item -LiteralPath $apkPath -Destination $output -Force
    Write-Output $output
} finally {
    if ($mapped) { & subst.exe $mapped /D }
}
