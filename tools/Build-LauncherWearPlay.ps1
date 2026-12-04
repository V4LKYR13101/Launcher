param(
    [ValidateSet('Both', 'Companion', 'Face')]
    [string] $Product = 'Both',
    [string] $AndroidSdk = "${env:ProgramFiles(x86)}\Android\android-sdk",
    [string] $JavaSdk = "$env:ProgramFiles\Eclipse Adoptium\jdk-21.0.12.101-hotspot",
    [string] $BuildToolsVersion = '37.0.0',
    [string] $BundleTool,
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
    param([string] $UnsignedBundle, [string] $SignedBundle)
    Invoke-BuildTool "$JavaSdk/bin/jarsigner.exe" @('-keystore', $keyStore,
        '-storepass:env', 'LAUNCHER_WEAR_PLAY_STOREPASS', '-keypass:env', 'LAUNCHER_WEAR_PLAY_STOREPASS',
        '-signedjar', $SignedBundle, $UnsignedBundle, $credential.UserName)
    Invoke-BuildTool "$JavaSdk/bin/jarsigner.exe" @('-verify', $SignedBundle)
    $validation = & "$JavaSdk/bin/java.exe" -jar $BundleTool validate "--bundle=$SignedBundle" 2>&1
    if ($LASTEXITCODE -ne 0) { throw ($validation -join [Environment]::NewLine) }
    Write-Host "Verified Play bundle: $SignedBundle"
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
$keyStore = Join-Path $SigningDirectory 'launcher-play-upload.p12'
$credential = Import-Clixml -LiteralPath (Join-Path $SigningDirectory 'launcher-play-upload.credential.xml')
if ($credential -isnot [pscredential]) { throw 'The Play upload credential must be a PSCredential.' }

$launcherRtk = (Get-Command rtk -ErrorAction SilentlyContinue).Source
if (-not $launcherRtk) {
    $launcherRtk = Join-Path $env:LOCALAPPDATA 'Microsoft/WinGet/Packages/rtk-ai.rtk_Microsoft.Winget.Source_8wekyb3d8bbwe/rtk.exe'
}

$root = Split-Path -Parent $PSScriptRoot
$face = Join-Path $root 'src/Launcher.WatchFace'
$wearProject = Join-Path $root 'src/Launcher.Wear/Launcher.Wear.csproj'
$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path
$work = Join-Path $tempRoot ("launcher-wear-play-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work, $OutputDirectory | Out-Null
$oldPassword = $env:LAUNCHER_WEAR_PLAY_STOREPASS
try {
    $env:LAUNCHER_WEAR_PLAY_STOREPASS = $credential.GetNetworkCredential().Password
    if ($Product -ne 'Face') {
        Invoke-BuildTool $launcherRtk @('dotnet', 'build', $wearProject, '-c', 'Release', '-warnaserror',
            '-p:LauncherDistribution=Play', "-p:AndroidSdkDirectory=$AndroidSdk", "-p:JavaSdkDirectory=$JavaSdk",
            '-o', (Join-Path $work 'wear'))
        Save-SignedBundle (Join-Path $work 'wear/com.kevlog.launcher.aab') (
            Join-Path $OutputDirectory 'Launcher-for-Wear-Play.aab')
    }
    if ($Product -eq 'Companion') { return }

    # The Play face is selected from the store and uses the Play companion’s complication providers.
    $manifest = [xml](Get-Content -LiteralPath "$face/AndroidManifest.xml" -Raw)
    $manifest.manifest.SetAttribute('package', 'com.kevlog.launcher.roll')
    $manifestPath = Join-Path $work 'AndroidManifest.xml'
    $manifest.Save($manifestPath)
    Copy-Item -LiteralPath "$face/res" -Destination $work -Recurse
    $facePath = Join-Path $work 'res/raw/watchface.xml'
    $faceXml = Get-Content -LiteralPath $facePath -Raw
    $kevlogProvider = 'primaryProvider="com.launcher.home/'
    if (-not $faceXml.Contains($kevlogProvider)) { throw 'Launcher Roll has no companion complication providers.' }
    [IO.File]::WriteAllText($facePath, $faceXml.Replace($kevlogProvider, 'primaryProvider="com.kevlog.launcher/'))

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
    Save-SignedBundle $unsigned (Join-Path $OutputDirectory 'Launcher-Roll-Play.aab')
}
finally {
    $env:LAUNCHER_WEAR_PLAY_STOREPASS = $oldPassword
    $resolvedWork = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path -Parent $resolvedWork) -eq $tempRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) -and
        (Split-Path -Leaf $resolvedWork) -match '^launcher-wear-play-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
