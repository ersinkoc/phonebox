[CmdletBinding()]
param([string[]]$Serial, [string]$Adb)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\install-apk.ps1"
$root = Split-Path $PSScriptRoot
$pkg = 'net.oxog.phonebox.deskpanel'
$sdk = $env:ANDROID_HOME
if (!$sdk) { $sdk = $env:ANDROID_SDK_ROOT }
if (!$sdk) { $sdk = "$env:LOCALAPPDATA\Android\Sdk" }
if (!$Adb) {
    $Adb = @("$sdk\platform-tools\adb.exe", 'C:\platform-tools\adb.exe', (Get-Command adb.exe -ErrorAction SilentlyContinue).Source) |
        Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
}
if (!$Adb) { throw 'Android platform tools are missing.' }
if (!$Serial) {
    $list = & $Adb devices
    if ($LASTEXITCODE) { throw 'Cannot list Android devices.' }
    $Serial = @(foreach ($line in $list) { if ($line -match '^(\S+)\s+device\s*$') { $Matches[1] } })
}
if (!$Serial) { throw 'Connect your phone and approve USB debugging.' }

function Get-PhoneBoxCode([string]$Device) {
    $old = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $lines = & $Adb -s $Device shell pm list packages -u --show-versioncode $pkg 2>&1
        $ok = $LASTEXITCODE -eq 0
    } finally { $ErrorActionPreference = $old }
    if ($ok) {
        foreach ($line in $lines) {
            if ("$line" -match '^package:net\.oxog\.phonebox\.deskpanel\s+versionCode:(\d+)\s*$') { return [long]$Matches[1] }
        }
    }
    $dump = & $Adb -s $Device shell dumpsys package $pkg
    if ($LASTEXITCODE) { throw "Cannot query $Device" }
    $inside = $false
    foreach ($line in $dump) {
        if ($line -match '^\s*Package \[([^\]]+)\]') { $inside = $Matches[1] -eq $pkg }
        if ($inside -and $line -match '^\s*versionCode=(\d+)') { return [long]$Matches[1] }
    }
    if ($ok -and !$lines -and (($dump -join ' ') -notmatch 'versionCode=')) { return 0 }
    throw "Could not establish the installed version on $Device. No downgrade attempted."
}

$dir = "$root\android\app\build\outputs\apk\release"
$apk = "$dir\app-release.apk"
$metadata = "$dir\output-metadata.json"
function Build-PhoneBoxPanel([long]$Code) {
    if ($Code -gt 2100000000) { throw 'Version code exceeds Android release limit.' }
    Write-Host "Building local PhoneBox version code $Code"
    $priorCode = $env:PHONEBOX_RELEASE_CODE
    $priorHome = $env:ANDROID_HOME
    Push-Location "$root\android"
    try {
        $env:ANDROID_HOME = $sdk
        $env:PHONEBOX_RELEASE_CODE = "$Code"
        & .\gradlew.bat :app:assembleRelease --no-configuration-cache --console=plain -q
        if ($LASTEXITCODE) { throw 'Android build failed.' }
    } finally {
        Pop-Location
        $env:PHONEBOX_RELEASE_CODE = $priorCode
        $env:ANDROID_HOME = $priorHome
    }
    $meta = Get-Content -Raw $metadata | ConvertFrom-Json
    if ($meta.applicationId -ne $pkg -or $meta.elements[0].versionCode -ne $Code -or $meta.elements[0].outputFile -ne 'app-release.apk') {
        throw 'Unexpected build output. Installation cancelled.'
    }
    $aapt = Get-ChildItem "$sdk\build-tools\*\aapt.exe" | Sort-Object FullName -Descending | Select-Object -First 1
    if (!$aapt) { throw 'Android SDK build-tools required to verify APK.' }
    $badging = @(& $aapt.FullName dump badging $apk)
    if ($LASTEXITCODE -or $badging[0] -notlike "package: name='$pkg' versionCode='$Code'*") { throw 'APK manifest does not match requested package and version.' }
}

$highest = 88L
if (Test-Path $metadata) {
    $previous = Get-Content -Raw $metadata | ConvertFrom-Json
    $highest = [Math]::Max($highest, [long]$previous.elements[0].versionCode)
}
foreach ($device in $Serial) {
    $installed = Get-PhoneBoxCode $device
    Write-Host "$device installed code $installed"
    $highest = [Math]::Max($highest, [long]$installed)
}
$code = $highest + 1
Build-PhoneBoxPanel $code
$failed = @()
foreach ($device in $Serial) {
    $temp = [IO.Path]::GetTempFileName()
    try {
        for ($attempt = 0; $attempt -lt 2; $attempt++) {
            $current = Get-PhoneBoxCode $device
            if ($current -ge $code -or $attempt) {
                $code = [Math]::Max([long]$current, [long]$code) + 1
                Build-PhoneBoxPanel $code
            }
            . "$PSScriptRoot\Verify-PhoneBoxLyrics.ps1"
            Test-PhoneBoxLyricsAssets -Path $apk -Apk
            $expected = (Get-FileHash $apk).Hash
            try {
                Install-PhoneBoxApk -Adb $Adb -ApkPath $apk -Serial $device
                break
            } catch {
                if ($attempt -or $_.Exception.Message -notmatch 'INSTALL_FAILED_VERSION_DOWNGRADE') { throw }
                Write-Warning "Android rejected version $code. Rechecking $device and rebuilding once."
            }
        }
        $paths = @(& $Adb -s $device shell pm path $pkg)
        if ($LASTEXITCODE -or !$paths.Count -or $paths[0] -notmatch '^package:(.+)$') { throw 'Cannot locate installed APK.' }
        $remote = $Matches[1].Trim()
        & $Adb -s $device pull $remote $temp
        if ($LASTEXITCODE -or (Get-FileHash $temp).Hash -ne $expected -or (Get-PhoneBoxCode $device) -ne $code) { throw 'Installed APK verification failed.' }
        Write-Host "$device verified version $code SHA256 $expected"
    } catch {
        $failed += $device
        Write-Warning "$device failed: $_"
    } finally { Remove-Item -LiteralPath $temp -ErrorAction SilentlyContinue }
}
if ($failed.Count) { throw "Unverified devices: $($failed -join ', ')" }


