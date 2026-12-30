$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$exe = "$env:LOCALAPPDATA\PhoneBox\app\PhoneBoxAgent.exe"
$python = (Get-Command pythonw.exe).Source
$sidecar = Join-Path $root 'phonebox_local.py'
if (!(Test-Path $exe) -or !(Test-Path $sidecar)) { throw 'PhoneBox installation incomplete.' }
function Test-PhoneBoxProxy {
    $tcp = New-Object Net.Sockets.TcpClient
    try { $tcp.Connect('127.0.0.1',18766); return $true }
    catch { return $false }
    finally { $tcp.Dispose() }
}
function Start-PhoneBoxSidecar {
    Start-Process -FilePath $python -ArgumentList ('"' + $sidecar + '" --ensure-agent') -WorkingDirectory $root -WindowStyle Hidden
}
if (!(Test-PhoneBoxProxy)) {
    Start-PhoneBoxSidecar
    Start-Sleep 2
    if (!(Test-PhoneBoxProxy)) { throw 'Local proxy unavailable. Existing agent left running.' }
}
$old = Get-Process PhoneBoxAgent -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
if ($old) { $old | Stop-Process -Force; Start-Sleep 2 }
Start-PhoneBoxSidecar
foreach ($i in 1..20) {
    Start-Sleep 1
    $running = Get-Process PhoneBoxAgent -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
    if ($running -and (Test-PhoneBoxProxy)) {
        Write-Host "PhoneBox restarted with local proxy. Agent PID $($running.Id)."
        return
    }
}
throw 'PhoneBox did not restart. Check sidecar.log.'
