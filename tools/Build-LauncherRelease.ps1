param(
    [switch] $Wear,
    [switch] $SkipBuild,
    [string] $AndroidSdk = "${env:ProgramFiles(x86)}/Android/android-sdk",
    [string] $JavaSdk = "$env:ProgramFiles/Eclipse Adoptium/jdk-21.0.12.101-hotspot",
    [string] $SigningDirectory = (Join-Path $env:USERPROFILE '.android/launcher-release'),
    [string] $OutputDirectory,
    [switch] $UseEnvironmentPassword
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$projectName = if ($Wear) { "Launcher.Wear" } else { "Launcher" }
$productName = if ($Wear) { "Launcher-for-Wear" } else { "Launcher" }
$project = Join-Path $root "src\$projectName\$projectName.csproj"
[xml]$projectSettings = Get-Content -LiteralPath $project -Raw
$version = $projectSettings.SelectSingleNode("/Project/PropertyGroup/ApplicationDisplayVersion[not(@Condition)]").InnerText
$buildNumber = $projectSettings.SelectSingleNode("/Project/PropertyGroup/ApplicationVersion[not(@Condition)]").InnerText

$keyDirectory = $SigningDirectory
$buildTools = Join-Path $AndroidSdk 'build-tools/37.0.0'

$releaseFolder = if ($Wear) { "wear-release" } else { "release" }
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $root "artifacts/$releaseFolder-$version-build-$buildNumber"
}

$unsignedApk = Join-Path $root "src\$projectName\bin\Release\net11.0-android\com.launcher.home.apk"

$alignedApk = Join-Path $outputDirectory "$productName-aligned.apk"

$releaseApk = Join-Path $outputDirectory "$productName-$version.apk"

$legacyKey = Join-Path $keyDirectory "launcher-legacy.keystore"

$releaseKey = Join-Path $keyDirectory "launcher-release.p12"

$lineage = Join-Path $keyDirectory "launcher-signing.lineage"

$apksigner = Join-Path $buildTools "apksigner.bat"

$zipalign = Join-Path $buildTools "zipalign.exe"

# Check required files
foreach ($file in @(
    $project,
    $legacyKey,
    $releaseKey,
    $lineage,
    $apksigner,
    $zipalign,
    (Join-Path $keyDirectory "signing-metadata.json")
)) {
    if (-not (Test-Path -LiteralPath $file)) {
        throw "Required file missing: $file"
    }
}

New-Item -ItemType Directory -Force -Path $outputDirectory |
    Out-Null

# Read production signing identity and password
$metadata = Get-Content `
    (Join-Path $keyDirectory "signing-metadata.json") `
    -Raw | ConvertFrom-Json

$productionPassword = $env:LAUNCHER_RELEASE_STOREPASS
if (-not $UseEnvironmentPassword) {
    $securePassword = Get-Content -LiteralPath (Join-Path $keyDirectory 'store-password.dpapi') -Raw | ConvertTo-SecureString
    $productionPassword = [Net.NetworkCredential]::new('', $securePassword).Password
}
if (-not $productionPassword) { throw 'Set LAUNCHER_RELEASE_STOREPASS with -UseEnvironmentPassword.' }

$previousJavaHome = $env:JAVA_HOME
$previousPassword = $env:LAUNCHER_RELEASE_STOREPASS
$previousLegacyPassword = $env:LAUNCHER_LEGACY_STOREPASS

try {
    $env:JAVA_HOME = $JavaSdk

    # Never put the production password directly
    # into the command-line arguments.
    $env:LAUNCHER_RELEASE_STOREPASS = $productionPassword

    # Existing legacy key password.
    $env:LAUNCHER_LEGACY_STOREPASS = "android"

    if (-not $SkipBuild) {
        Write-Host "Building $productName $version..." -ForegroundColor Cyan

        $launcherDotnet = 'dotnet'
        $launcherDotnetArgs = @()
        $launcherRtk = (Get-Command rtk -ErrorAction SilentlyContinue).Source
        if ($launcherRtk) {
            $launcherDotnet = $launcherRtk
            $launcherDotnetArgs = @('dotnet')
        }
        & $launcherDotnet @launcherDotnetArgs build $project `
            -c Release `
            "-p:LauncherDistribution=Kevlog" `
            "-p:JavaSdkDirectory=$JavaSdk" `
            "-p:AndroidSdkDirectory=$AndroidSdk" `
            "-p:ApplicationDisplayVersion=$version" `
            "-p:ApplicationVersion=$buildNumber"

        if ($LASTEXITCODE -ne 0) {
            throw "Release build failed."
        }
    }

    if (-not (Test-Path -LiteralPath $unsignedApk)) {
        throw "Unsigned APK not found: $unsignedApk"
    }

    $badging = & (Join-Path $buildTools "aapt2.exe") dump badging $unsignedApk
    if ($LASTEXITCODE -ne 0 -or $badging[0] -notmatch "^package: name='com\.launcher\.home' versionCode='$buildNumber' versionName='$([regex]::Escape($version))'") {
        throw "The unsigned APK version does not match $productName $version (build $buildNumber)."
    }

    Write-Host "Aligning APK..." -ForegroundColor Cyan

    & $zipalign -f -P 16 4 $unsignedApk $alignedApk

    if ($LASTEXITCODE -ne 0) {
        throw "APK alignment failed."
    }

    Write-Host "Signing with production lineage..." -ForegroundColor Cyan

    & $apksigner sign `
        --ks $legacyKey `
        --ks-key-alias androiddebugkey `
        --ks-pass env:LAUNCHER_LEGACY_STOREPASS `
        --key-pass env:LAUNCHER_LEGACY_STOREPASS `
        --next-signer `
        --ks $releaseKey `
        --ks-key-alias launcher-release `
        --ks-pass env:LAUNCHER_RELEASE_STOREPASS `
        --key-pass env:LAUNCHER_RELEASE_STOREPASS `
        --lineage $lineage `
        --rotation-min-sdk-version 28 `
        --out $releaseApk `
        $alignedApk

    if ($LASTEXITCODE -ne 0) {
        throw "Production APK signing failed."
    }

    Write-Host "Verifying signing certificate..." -ForegroundColor Cyan

    $verification = & $apksigner verify `
        --verbose `
        --print-certs `
        $releaseApk

    if ($LASTEXITCODE -ne 0) {
        throw "APK signature verification failed."
    }

    $verification | Out-Host

    $expectedCertificate = $metadata.certificateSha256

    if (
        ($verification -join "`n").ToUpperInvariant() -notmatch
        $expectedCertificate.ToUpperInvariant()
    ) {
        throw "APK does not contain the expected production certificate."
    }

    & $zipalign -c -P 16 4 $releaseApk

    if ($LASTEXITCODE -ne 0) {
        throw "Signed APK alignment verification failed."
    }

    # Save metadata for GitHub / website updates
    $hash = (Get-FileHash $releaseApk -Algorithm SHA256).Hash

    $size = (Get-Item $releaseApk).Length

    $releaseInfo = @{
        version = $version
        build = $buildNumber
        file = "$productName-$version.apk"
        bytes = $size
        sha256 = $hash
        minimumSdk = [int]$projectSettings.Project.PropertyGroup.SupportedOSPlatformVersion
    }

    $releaseInfo |
        ConvertTo-Json |
        Set-Content `
            (Join-Path $outputDirectory "release-info.json")

    Write-Host ""
    Write-Host "RELEASE READY" -ForegroundColor Green
    Write-Host "APK: $releaseApk"
    Write-Host "Version: $version"
    Write-Host "Build: $buildNumber"
    Write-Host "SHA256: $hash"
}
finally {
    $env:LAUNCHER_RELEASE_STOREPASS = $previousPassword
    $env:LAUNCHER_LEGACY_STOREPASS = $previousLegacyPassword

    $env:JAVA_HOME = $previousJavaHome
}
