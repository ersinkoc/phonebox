# Run locally once on the Windows PC that built the installed PhoneBox APK.
[CmdletBinding()]
param([switch]$UploadSigningKey)
$ErrorActionPreference = 'Stop'
$repo = 'MohaMedTArEk912/phonebox'
$keytool = if (Get-Command keytool.exe -ErrorAction SilentlyContinue) { 'keytool.exe' } else { 'C:\Program Files\Java\jdk-21\bin\keytool.exe' }
$key = Join-Path $HOME '.android\debug.keystore'
$expected = 'c1a6d3fcdf77d60ce0f5790c4893ee2b79e2047cbd6947fdd74a6e1a5edf1ade'
$cert = [IO.Path]::GetTempFileName()
try {
    & $keytool -exportcert -keystore $key -storepass android -alias androiddebugkey -file $cert
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $cert).Hash -ne $expected) {
        throw 'This is not the signing certificate used for your local PhoneBox build.'
    }
} finally {
    Remove-Item -LiteralPath $cert -Force
}
if (!$UploadSigningKey) {
    Write-Host "Certificate matches. Pass -UploadSigningKey to share the debug signing key with $repo Actions and start a release."
    return
}
function Set-PhoneBoxSecret([string]$Name, [string]$Value) {
    $Value | gh secret set $Name --repo $repo
    if ($LASTEXITCODE -ne 0) { throw "Could not save $Name. Check gh auth status and repository permissions." }
}
# Copy only the matching entry. Never upload unrelated entries from the source store.
$copy = Join-Path ([IO.Path]::GetTempPath()) ("phonebox-" + [guid]::NewGuid() + ".p12")
try {
    $env:PHONEBOX_TEMP_PASS = [guid]::NewGuid().ToString('N')
    & $keytool -importkeystore -noprompt -srckeystore $key -srcstorepass android -srcalias androiddebugkey -srckeypass android -destkeystore $copy -deststoretype PKCS12 -deststorepass:env PHONEBOX_TEMP_PASS -destkeypass:env PHONEBOX_TEMP_PASS
    if ($LASTEXITCODE -ne 0) { throw 'Could not package the Android signing entry.' }
    Set-PhoneBoxSecret PHONEBOX_STORE_PASSWORD $env:PHONEBOX_TEMP_PASS
    Set-PhoneBoxSecret PHONEBOX_KEY_PASSWORD $env:PHONEBOX_TEMP_PASS
    Set-PhoneBoxSecret PHONEBOX_KEY_ALIAS androiddebugkey
    Set-PhoneBoxSecret PHONEBOX_KEYSTORE_BASE64 ([Convert]::ToBase64String([IO.File]::ReadAllBytes($copy)))
} finally {
    Remove-Item Env:PHONEBOX_TEMP_PASS -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $copy) { Remove-Item -LiteralPath $copy -Force }
}
gh workflow run auto-release.yml --ref main --repo $repo
if ($LASTEXITCODE -ne 0) { throw 'Secrets saved. Start Auto Release manually in GitHub Actions.' }
Write-Host 'Release requested. Keep your phone connected by USB and use PhoneBox Check now when the release finishes.'

