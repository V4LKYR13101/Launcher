param(
    [ValidateSet('Both', 'Companion', 'Face', 'Phone', 'All')]
    [string] $Product = 'Both',
    [string] $AndroidSdk = "${env:ProgramFiles(x86)}\Android\android-sdk",
    [string] $JavaSdk = "$env:ProgramFiles\Eclipse Adoptium\jdk-21.0.12.101-hotspot",
    [string] $BuildToolsVersion = '37.0.0',
    [string] $BundleTool,
    [string] $KeyStore,
    [string] $KeyAlias,
    [string] $SigningDirectory = (Join-Path $env:USERPROFILE '.android/launcher-play-upload'),
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/play/wear')
)

$ErrorActionPreference = 'Stop'

function Invoke-BuildTool {
    param([string] $Executable, [string[]] $Arguments)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Executable exited with code $LASTEXITCODE." }
}

function Save-SignedBundle {
    param([string] $UnsignedBundle, [string] $SignedBundle, [string] $Package, [string] $Version, [string] $Build)
    Invoke-BuildTool "$JavaSdk/bin/jarsigner.exe" @('-keystore', $keyStore,
        '-storepass:env', 'LAUNCHER_WEAR_PLAY_STOREPASS', '-keypass:env', 'LAUNCHER_WEAR_PLAY_STOREPASS',
        '-signedjar', $SignedBundle, $UnsignedBundle, $KeyAlias)
    Invoke-BuildTool "$JavaSdk/bin/jarsigner.exe" @('-verify', $SignedBundle)
    $validation = & "$JavaSdk/bin/java.exe" -jar $BundleTool validate "--bundle=$SignedBundle" 2>&1
    if ($LASTEXITCODE -ne 0) { throw ($validation -join [Environment]::NewLine) }
    $manifestText = Invoke-BuildTool "$JavaSdk/bin/java.exe" @('-jar', $BundleTool, 'dump', 'manifest', "--bundle=$SignedBundle")
    [xml]$bundleManifest = $manifestText -join [Environment]::NewLine
    $ns = 'http://schemas.android.com/apk/res/android'
    if ($bundleManifest.manifest.package -cne $Package -or
        $bundleManifest.manifest.GetAttribute('versionName', $ns) -cne $Version -or
        $bundleManifest.manifest.GetAttribute('versionCode', $ns) -cne $Build) {
        throw "Unexpected package or version in $SignedBundle. Expected $Package $Version ($Build)."
    }
    Write-Host "Verified Play bundle: $Package $Version ($Build) at $SignedBundle"
}

function Build-PlayApp {
    param([string] $Project, [string] $Name, [string] $WorkDirectory)

    [xml]$settings = Get-Content -LiteralPath $Project -Raw
    $version = $settings.SelectSingleNode('/Project/PropertyGroup/ApplicationDisplayVersion[contains(@Condition, "Play")]').InnerText
    $build = $settings.SelectSingleNode('/Project/PropertyGroup/ApplicationVersion[contains(@Condition, "Play")]').InnerText
    Invoke-BuildTool $launcherDotnet ($launcherDotnetArgs + @('build', $Project, '-c', 'Release', '-warnaserror',
        '-p:LauncherDistribution=Play', "-p:AndroidSdkDirectory=$AndroidSdk", "-p:JavaSdkDirectory=$JavaSdk",
        '-o', $WorkDirectory))
    Save-SignedBundle (Join-Path $WorkDirectory 'com.kevlog.launcher.aab') (
        Join-Path $OutputDirectory "$Name.aab") 'com.kevlog.launcher' $version $build
}

if (-not $BundleTool) {
    $dotnetInstall = Split-Path -Parent (Get-Command dotnet).Source
    $BundleTool = (Get-ChildItem "$dotnetInstall/packs/Microsoft.Android.Sdk.Windows" -Directory |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName 'tools/bundletool.jar' } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Select-Object -First 1)
}
if (-not $BundleTool) { throw 'Bundletool is required. Pass its JAR path with -BundleTool.' }

$aapt = Join-Path $AndroidSdk "build-tools/$BuildToolsVersion/aapt2.exe"
$androidJar = Join-Path $AndroidSdk 'platforms/android-36/android.jar'
$storePassword = $env:LAUNCHER_WEAR_PLAY_STOREPASS
if ($KeyStore -or $KeyAlias) {
    if (-not $KeyStore -or -not $KeyAlias -or -not $storePassword) {
        throw 'Explicit signing requires -KeyStore, -KeyAlias and LAUNCHER_WEAR_PLAY_STOREPASS.'
    }
}
else {
    $KeyStore = Join-Path $SigningDirectory 'launcher-play-upload.p12'
    $credential = Import-Clixml -LiteralPath (Join-Path $SigningDirectory 'launcher-play-upload.credential.xml')
    if ($credential -isnot [pscredential]) { throw 'The Play upload credential must be a PSCredential.' }
    $KeyAlias = $credential.UserName
    $storePassword = $credential.GetNetworkCredential().Password
}

$launcherDotnet = 'dotnet'
$launcherDotnetArgs = @()
$launcherRtk = (Get-Command rtk -ErrorAction SilentlyContinue).Source
if ($launcherRtk) {
    $launcherDotnet = $launcherRtk
    $launcherDotnetArgs = @('dotnet')
}

$root = Split-Path -Parent $PSScriptRoot
$face = Join-Path $root 'src/Launcher.WatchFace'
$wearProject = Join-Path $root 'src/Launcher.Wear/Launcher.Wear.csproj'
$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path
$work = Join-Path $tempRoot ("launcher-wear-play-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work, $OutputDirectory | Out-Null
$oldPassword = $env:LAUNCHER_WEAR_PLAY_STOREPASS
try {
    $env:LAUNCHER_WEAR_PLAY_STOREPASS = $storePassword
    if ($Product -in @('Phone', 'All')) {
        Build-PlayApp (Join-Path $root 'src/Launcher/Launcher.csproj') 'Launcher-Phone-Play' (Join-Path $work 'phone')
    }
    if ($Product -in @('Companion', 'Both', 'All')) {
        Build-PlayApp $wearProject 'Launcher-for-Wear-Play' (Join-Path $work 'wear')
    }
    if ($Product -notin @('Face', 'Both', 'All')) { return }

    # The Play face is selected from the store and uses the Play companion’s complication providers.
    $manifest = [xml](Get-Content -LiteralPath "$face/AndroidManifest.xml" -Raw)
    $manifest.manifest.SetAttribute('package', 'com.kevlog.launcher.roll')
    $androidNamespace = 'http://schemas.android.com/apk/res/android'
    $rollBuild = '16'
    $rollVersion = '1.1.5'
    $manifest.manifest.SetAttribute('versionCode', $androidNamespace, $rollBuild) | Out-Null
    $manifest.manifest.SetAttribute('versionName', $androidNamespace, $rollVersion) | Out-Null
    $manifestPath = Join-Path $work 'AndroidManifest.xml'
    $manifest.Save($manifestPath)
    Copy-Item -LiteralPath "$face/res" -Destination $work -Recurse
    Invoke-BuildTool 'python' @((Join-Path $PSScriptRoot 'prepare_roll_play_face.py'), "$work/res",
        (Join-Path $root 'src/Launcher/Assets'))

    $compiled = Join-Path $work 'compiled.zip'
    $proto = Join-Path $work 'proto.apk'
    Invoke-BuildTool $aapt @('compile', '--dir', "$work/res", '-o', $compiled)
    Invoke-BuildTool $aapt @('link', '--proto-format', '-I', $androidJar,
        '--manifest', $manifestPath, '-o', $proto, $compiled)

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $modulePath = Join-Path $work 'base.zip'
    $protoZip = [IO.Compression.ZipFile]::OpenRead($proto)
    try {
        $module = [IO.Compression.ZipFile]::Open($modulePath, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($entry in $protoZip.Entries) {
                $name = $entry.FullName
                if ($name -eq 'AndroidManifest.xml') { $name = "manifest/$name" }
                if ($name -notmatch '^(manifest/AndroidManifest\.xml|resources\.pb|res/.+)$') { continue }
                $entryStream = $entry.Open()
                try {
                    $output = $module.CreateEntry($name).Open()
                    try { $entryStream.CopyTo($output) }
                    finally { $output.Dispose() }
                }
                finally { $entryStream.Dispose() }
            }
        }
        finally { $module.Dispose() }
    }
    finally { $protoZip.Dispose() }

    $unsigned = Join-Path $work 'Launcher-Roll.aab'
    Invoke-BuildTool "$JavaSdk/bin/java.exe" @('-jar', $BundleTool, 'build-bundle',
        "--modules=$modulePath", "--output=$unsigned")
    Save-SignedBundle $unsigned (Join-Path $OutputDirectory 'Launcher-Roll-Play.aab') 'com.kevlog.launcher.roll' $rollVersion $rollBuild
}
finally {
    $env:LAUNCHER_WEAR_PLAY_STOREPASS = $oldPassword
    $resolvedWork = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path -Parent $resolvedWork) -eq $tempRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) -and
        (Split-Path -Leaf $resolvedWork) -match '^launcher-wear-play-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
