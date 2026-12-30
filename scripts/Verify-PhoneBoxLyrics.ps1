function Test-PhoneBoxLyricsAssets {
    param([string]$Path, [switch]$Apk)
    $www = Join-Path (Split-Path $PSScriptRoot) 'android\app\src\main\assets\www'
    $assets = @('style.css','widgets/lyrics.js','widgets/lyrics-card.js','widgets/lyrics-studio.js',
        'widgets/lyric-breaks.js','widgets/lyric-timing.js','widgets/lyric-styles.js','widgets/brat-lyrics.js')
    $archive = $null
    try {
        if ($Apk) {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $archive = [IO.Compression.ZipFile]::OpenRead($Path)
        } else {
            $encoding = [Text.Encoding]::GetEncoding(28591)
            $binary = $encoding.GetString([IO.File]::ReadAllBytes($Path))
        }
        foreach ($name in $assets) {
            $source = Join-Path $www $name
            if ($Apk) {
                $entry = $archive.GetEntry("assets/www/$name")
                if (!$entry) { throw "Missing APK resource: $name" }
                $stream = $entry.Open()
                try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
                finally { $stream.Dispose() }
                if ($hash -ne (Get-FileHash -LiteralPath $source).Hash) { throw "Outdated Android resource: $name" }
            } elseif (!$binary.Contains($encoding.GetString([IO.File]::ReadAllBytes($source)))) {
                throw "Outdated Windows resource: $name"
            }
        }
        Write-Host "Verified all eight lyrics resources in $Path"
    } finally { if ($archive) { $archive.Dispose() } }
}
