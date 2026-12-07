param(
    [string] $AndroidSdk = $env:ANDROID_HOME,
    [string] $JavaSdk = $env:JAVA_HOME,
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/contributor')
)

$ErrorActionPreference = 'Stop'
if (-not $AndroidSdk -or -not $JavaSdk) {
    throw 'Set ANDROID_HOME to your Android SDK and JAVA_HOME to JDK 21.'
}
$aapt = Join-Path $AndroidSdk 'build-tools/37.0.0/aapt2.exe'
$apksigner = Join-Path $AndroidSdk 'build-tools/37.0.0/apksigner.bat'
if (-not (Test-Path -LiteralPath $aapt) -or -not (Test-Path -LiteralPath "$JavaSdk/bin/javac.exe")) {
    throw 'Set ANDROID_HOME to an Android SDK with build-tools 37.0.0 and JAVA_HOME to JDK 21.'
}

$project = Join-Path $PSScriptRoot '../src/Launcher/Launcher.csproj'
$package = 'com.kevlog.launcher.contrib'
$previousJava = $env:JAVA_HOME
$tempRoot = [IO.Path]::GetTempPath()
$work = Join-Path $tempRoot ("launcher-contributor-build-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $env:JAVA_HOME = $JavaSdk
    dotnet build $project -c Debug -warnaserror -o $work '-p:LauncherDistribution=Play' "-p:ApplicationId=$package" `
        '-p:AndroidPackageFormats=apk' '-p:RestoreLockedMode=true' "-p:JavaSdkDirectory=$JavaSdk" "-p:AndroidSdkDirectory=$AndroidSdk"
    if ($LASTEXITCODE -ne 0) { throw 'Contributor APK build failed.' }

    $apk = Join-Path $work "$package-Signed.apk"
    $badging = & $aapt dump badging $apk
    if ($LASTEXITCODE -ne 0 -or $badging[0] -notmatch "^package: name='$([regex]::Escape($package))' ") {
        throw "Expected an APK with application ID $package."
    }
    $manifest = & $aapt dump xmltree --file AndroidManifest.xml $apk
    if ($LASTEXITCODE -ne 0 -or -not ($manifest -match ('android:authorities.*' + [regex]::Escape("$package.searchfiles")))) {
        throw 'Contributor APK is missing its own file provider authority.'
    }
    if ($manifest -match 'android:authorities.*"com\.(kevlog\.launcher|launcher\.home)\.(searchfiles|updates)"') {
        throw 'Contributor APK shares a file provider authority with a release package.'
    }
    & $apksigner verify $apk
    if ($LASTEXITCODE -ne 0) { throw 'Contributor APK signature verification failed.' }

    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    Copy-Item -LiteralPath $apk -Destination (Join-Path $OutputDirectory 'Launcher-contributor-debug.apk') -Force
}
finally {
    $env:JAVA_HOME = $previousJava
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path -Parent $resolved) -eq $tempRoot.TrimEnd('\') -and
        (Split-Path -Leaf $resolved) -match '^launcher-contributor-build-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
