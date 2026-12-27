$ErrorActionPreference = 'Stop'
$folder = Join-Path $env:ProgramFiles 'PhoneBox Sensors'
$exe = Join-Path $folder 'LibreHardwareMonitor.exe'
if (!(Test-Path -LiteralPath $exe)) {
    $archive = Join-Path $PSScriptRoot '_hardware-monitor.zip'
    $digest = '086d9f1b5a99e643edc2cfaaac16051685b551e4c5ac0b32a57c58c0e529c001'
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $digest) {
        throw 'LibreHardwareMonitor archive digest mismatch.'
    }
    Expand-Archive -LiteralPath $archive -DestinationPath $folder
}
$remote = @('0.0.0.1-126.255.255.255','128.0.0.0-255.255.255.255','::2-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff')
if (!(Get-NetFirewallRule -Name 'PhoneBox-Sensors-NoLan' -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -Name 'PhoneBox-Sensors-NoLan' -DisplayName 'PhoneBox sensors - no network access to port 8085' -Direction Inbound -Action Block -Protocol TCP -LocalPort 8085 -RemoteAddress $remote -Profile Any | Out-Null
}
if (!(Get-NetFirewallRule -Name 'PhoneBox-Sensors-NoInternet' -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -Name 'PhoneBox-Sensors-NoInternet' -DisplayName 'PhoneBox sensors - block outbound internet' -Direction Outbound -Action Block -Program $exe -RemoteAddress $remote -Profile Any | Out-Null
}
$configPath = [IO.Path]::ChangeExtension($exe, '.config')
[xml]$config = if (Test-Path -LiteralPath $configPath) {
    Get-Content -LiteralPath $configPath -Raw
} else { '<configuration><appSettings/></configuration>' }
$settings = $config.configuration.SelectSingleNode('appSettings')
if (!$settings) {
    $settings = $config.CreateElement('appSettings')
    [void]$config.configuration.AppendChild($settings)
}
foreach ($entry in @{listenerIp='127.0.0.1';listenerPort='8085';runWebServerMenuItem='true';startMinMenuItem='true';minTrayMenuItem='true';hddMenuItem='false';nicMenuItem='false'}.GetEnumerator()) {
    $item = $settings.SelectSingleNode("add[@key='$($entry.Key)']")
    if (!$item) {
        $item = $config.CreateElement('add')
        $item.SetAttribute('key', $entry.Key)
        [void]$settings.AppendChild($item)
    }
    $item.SetAttribute('value', $entry.Value)
}
$config.Save($configPath)
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$action = New-ScheduledTaskAction -Execute $exe -WorkingDirectory $folder
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
$taskName = 'PhoneBox Local Sensors'
$task = Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue
if ($task) {
    $task.Settings.ExecutionTimeLimit = 'PT0S'
    $task.Settings.DisallowStartIfOnBatteries = $false
    $task.Settings.StopIfGoingOnBatteries = $false
    $task.Settings.StartWhenAvailable = $true
    $task.Settings.RestartCount = 3
    $task.Settings.RestartInterval = 'PT1M'
    Set-ScheduledTask -TaskName $taskName -TaskPath $task.TaskPath -Settings $task.Settings | Out-Null
} else {
    $taskSettings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) `
        -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable `
        -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
    Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Action $action -Trigger $trigger `
        -Principal $principal -Settings $taskSettings | Out-Null
}
Start-ScheduledTask -TaskName $taskName -TaskPath '\'
