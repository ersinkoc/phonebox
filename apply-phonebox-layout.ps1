$ErrorActionPreference = 'Stop'
$url = 'http://127.0.0.1:8765'
$config = Invoke-RestMethod "$url/api/settings" -ResponseHeadersVariable responseHeaders
$spotify = $config.pages | Where-Object id -eq 'spotify-library'
$library = $spotify.widgets | Where-Object id -eq 'library-browser'
$prefix = ($library.options.dashboard -split '/')[0]

function New-Widget($id, $type, $x, $y, $w, $h, $options = @{}) {
    @{ id = $id; type = $type; x = $x; y = $y; w = $w; h = $h; options = $options }
}

function New-Panel($id, $route, $x, $y, $w, $h) {
    New-Widget $id hadash $x $y $w $h @{
        address = $library.options.address
        dashboard = "$prefix/$route"
        kiosk = $false
        transparent = $true
    }
}

$ai = $config.pages | Where-Object id -eq ai
$ai.widgets = @((New-Panel 'coding-dashboard' coding 0 0 12 6))
$work = $config.pages | Where-Object id -eq work
$work.widgets = @((New-Panel 'session-browser' sessions 0 0 8 6),
    (New-Widget 'github' github 8 0 4 6))
$deck = $config.pages | Where-Object id -eq deck
$keys = $deck.widgets | Where-Object type -eq shortcuts | Select-Object -First 1
$keys.x = 0
$keys.y = 2
$keys.w = 5
$keys.h = 4
$deck.widgets = @((New-Panel 'project-launcher' launcher 0 0 5 2), $keys,
    (New-Widget 'installed-apps' apps 5 0 7 6 @{
        title = 'Windows apps'; search = $true; confirm = $true
        pinned = 'Visual Studio Code, Antigravity IDE, Spotify, Calculator, Task Manager'
    }))
$config.antigravity.sessions = $true
$config.antigravity.shareSessionTitles = $true
$config.codexBar.providers = @('codex', 'antigravity')
$config.codexBar.codexLiveQuota = $false
$config.display.pageBar = 'bar'
$config.display.pageBarSide = 'bottom'
$queue = ($spotify.widgets | Where-Object type -eq stack).options.widgets | Where-Object type -eq 'media-queue'
$queue.options | Add-Member -Force NoteProperty covers $false

$homePage = $config.pages | Where-Object id -eq home
$headerWidgets = @($homePage.widgets | Where-Object type -in 'clock', 'media')
$metrics = @('cpu', 'cputemp', 'gpu', 'gputemp', 'ram', 'net')
$homePage.widgets = $headerWidgets + @(for ($index = 0; $index -lt $metrics.Length; $index++) {
    New-Widget ("home-" + $metrics[$index]) stat ($index * 2) 4 2 2 @{metric = $metrics[$index]}
})
$system = $config.pages | Where-Object id -eq system
$system.widgets = @(
    (New-Widget 'cpu-history' chart 0 0 4 3 @{metrics = @('cpu', 'cputemp')}),
    (New-Widget 'gpu-history' chart 4 0 4 3 @{metrics = @('gpu', 'gputemp')}),
    (New-Widget 'primary-gpu' gpu 8 0 4 3 @{adapter = '0'}),
    (New-Widget 'cpu-live' stat 0 3 2 3 @{metric = 'cpu'}),
    (New-Widget 'cpu-temperature' stat 2 3 2 3 @{metric = 'cputemp'}),
    (New-Widget 'gpu-live' stat 4 3 2 3 @{metric = 'gpu'}),
    (New-Widget 'gpu-temperature' stat 6 3 2 3 @{metric = 'gputemp'}),
    (New-Widget 'integrated-gpu' gpu 8 3 4 3 @{adapter = '1'})
)

$save = @{
    Method = 'Put'
    Headers = @{'X-Config-Version' = [string]$responseHeaders['X-Config-Version'][0]}
    ContentType = 'application/json'
    Body = ConvertTo-Json $config -Compress -Depth 100
}
Invoke-RestMethod "$url/api/settings" @save | Out-Null
