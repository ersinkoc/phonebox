$ErrorActionPreference = 'Stop'
$agent = (Get-Process -Name PhoneBoxAgent | Select-Object -First 1).Path
$expected = Join-Path $env:LOCALAPPDATA 'PhoneBox\app\PhoneBoxAgent.exe'
if (!$agent -or $agent -ne $expected) { throw 'The running agent is outside the expected installation.' }
$ruleName = 'PhoneBox-Require-Loopback-Proxy'
if (!(Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -Name $ruleName -DisplayName 'PhoneBox - require local proxy for external traffic' -Direction Outbound -Action Block -Program $expected -Profile Any -RemoteAddress @('0.0.0.1-126.255.255.255','128.0.0.0-255.255.255.255','::2-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff') | Out-Null
}
