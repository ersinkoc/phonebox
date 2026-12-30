param([string[]]$Serial)
$ErrorActionPreference = 'Stop'
# Always rebuild: the PC embeds the web panel and local edits need not have a new git hash.
$root = Split-Path $PSScriptRoot
$head = git -C $root rev-parse HEAD
if (!$head) { throw 'Cannot verify checkout.' }
& "$PSScriptRoot\install.ps1"
$exe = "$env:LOCALAPPDATA\PhoneBox\app\PhoneBoxAgent.exe"
if ((Get-Item $exe).VersionInfo.ProductVersion -notlike "*$head*" -or
    !(Get-Process PhoneBoxAgent -ErrorAction SilentlyContinue | Where-Object Path -eq $exe)) {
    throw 'PC agent version or running process could not be verified.'
}
. "$PSScriptRoot\Verify-PhoneBoxLyrics.ps1"
Test-PhoneBoxLyricsAssets -Path (Join-Path (Split-Path $exe) "PhoneBoxAgent.dll")
Write-Host "PC agent running from $head with the local panel build"
& "$PSScriptRoot\Update-PhoneBoxPanel.ps1" -Serial $Serial

