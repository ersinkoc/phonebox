param([Parameter(Mandatory)][string]$PublishedAgent)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $PublishedAgent).Path
$app = Join-Path $env:LOCALAPPDATA 'PhoneBox\app'
$target = Join-Path $app 'PhoneBoxAgent.exe'
$settingsDir = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { Join-Path $env:USERPROFILE '.claude' }
$settingsFile = Join-Path $settingsDir 'settings.json'
$stored = if (Test-Path -LiteralPath $settingsFile) { Get-Content -Raw -LiteralPath $settingsFile } else { $null }
$settings = if ($null -ne $stored) { $stored | ConvertFrom-Json -AsHashtable } else { @{} }
$node = (Get-Command node.exe -CommandType Application).Source
$helper = Join-Path $app 'claude-local.cjs'
$shellNode = $node.Replace('\', '/')
$shellHelper = $helper.Replace('\', '/')
if ($shellHelper -notmatch '^[a-zA-Z]:/[-a-zA-Z0-9_./]+$') { throw 'The installer requires a home path without spaces or shell metacharacters for the Claude status line.' }
# Start Node through PATH for the status line. Bash and PowerShell both handle this command.
$line = "node.exe $shellHelper quota"
if ($settings.statusLine -and $settings.statusLine.command -ne $line) {
    throw 'Claude Code already has another status line. Merge it before enabling local quota.'
}
$settings.statusLine = @{ type='command'; command=$line }
if (!$settings.hooks) { $settings.hooks = @{} }
$events = [ordered]@{
    SessionStart=''; UserPromptSubmit=''; PermissionRequest=''; PreToolUse='AskUserQuestion|ExitPlanMode';
    PostToolUse=''; PostToolUseFailure='';
    Notification='elicitation_dialog|elicitation_url_dialog|agent_needs_input|elicitation_response';
    Stop=''; StopFailure=''; SessionEnd=''
}
foreach ($event in $events.GetEnumerator()) {
    $entries = @($settings.hooks[$event.Key] | Where-Object { $_ -ne $null })
    # Preserve other hooks, including those sharing the same matcher group.
    $entries = @(foreach ($entry in $entries) {
        $remaining = @($entry.hooks | Where-Object { !($_.command -eq $shellNode -and $_.args -contains $shellHelper) })
        if ($remaining.Count) { $entry.hooks = $remaining; $entry }
    })
    $group = @{ hooks = @(@{ type='command'; command=$shellNode; args=@($shellHelper,'attention'); timeout=3 }) }
    if ($event.Value) { $group.matcher = $event.Value }
    $settings.hooks[$event.Key] = @($entries + $group)
}

$running = Get-Process PhoneBoxAgent -ErrorAction SilentlyContinue | Where-Object Path -eq $target
if ($running) { throw 'Quit the installed PhoneBox from its tray before updating it.' }
New-Item -ItemType Directory -Force -Path $app,$settingsDir | Out-Null
Copy-Item -LiteralPath $source -Destination $target -Force
if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $target).Hash) { throw 'The copied agent did not match the verified build.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'claude-local.cjs') -Destination $helper -Force
$notices = Join-Path (Split-Path $source) 'THIRD-PARTY-NOTICES.txt'
if (Test-Path -LiteralPath $notices) { Copy-Item -LiteralPath $notices -Destination $app -Force }

$temp = Join-Path $settingsDir ('.phonebox-local-' + [guid]::NewGuid().ToString('N') + '.json')
try {
    $settings | ConvertTo-Json -Depth 64 | Set-Content -LiteralPath $temp -Encoding utf8NoBOM
    if ($null -ne $stored) {
        if ((Get-Content -Raw -LiteralPath $settingsFile) -cne $stored) { throw 'Claude settings changed during setup. Run this installer again.' }
        [IO.File]::Replace($temp, $settingsFile, "$settingsFile.before-phonebox-local-$([guid]::NewGuid().ToString('N')).bak")
    } else { [IO.File]::Move($temp, $settingsFile) }
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'PhoneBox.lnk'))
$shortcut.TargetPath = $target
$shortcut.WorkingDirectory = $app
$shortcut.Save()
$process = Start-Process -FilePath $target -WorkingDirectory $app -WindowStyle Hidden -PassThru
for ($i = 0; $i -lt 35; $i++) {
    if ($process.HasExited) { throw 'PhoneBox stopped before its local settings became available.' }
    try {
        Invoke-RestMethod http://127.0.0.1:8765/api/info -TimeoutSec 2 | Out-Null
        Write-Output 'Installed PhoneBox from the patched upstream source. Local settings are responding.'
        return
    } catch { Start-Sleep -Milliseconds 300 }
}
throw 'PhoneBox did not open its local settings during startup.'
