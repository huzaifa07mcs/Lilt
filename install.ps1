param([switch]$Launch)
$ErrorActionPreference = 'Stop'
function Get-LiltExecutableHash([string]$Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $stream = [IO.File]::OpenRead($Path)
        try { return [BitConverter]::ToString($sha.ComputeHash($stream)) }
        finally { $stream.Dispose() }
    } finally { $sha.Dispose() }
}
$source = Join-Path $PSScriptRoot 'dist\Lilt.exe'
if (-not (Test-Path -LiteralPath $source)) { throw 'Build Lilt first with build.ps1.' }
$sourceHash = Get-LiltExecutableHash $source
$folder = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Lilt Widget'
$target = Join-Path $folder 'Lilt.exe'
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$link = Join-Path $desktop 'Lilt - Spotify Lyrics.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($link)
# Desktop shortcuts may expose the physical path of a packaged host's LocalAppData.
$redirected = Join-Path $env:LOCALAPPDATA 'Packages\OpenAI.Codex_2p2nqsd0c76g0\LocalCache\Local\Lilt Widget\Lilt.exe'
$liltPaths = @($target,$redirected)
if ($shortcut.TargetPath -and $liltPaths -notcontains $shortcut.TargetPath) { throw "An existing shortcut at $link points to another application." }
if ($shortcut.TargetPath -eq $redirected) {
    $target=$redirected
    $folder=Split-Path -Parent $target
}
New-Item -ItemType Directory -Path $folder -Force | Out-Null
if (!(Test-Path -LiteralPath $target) -or $sourceHash -ne (Get-LiltExecutableHash $target)) {
    $staged = Join-Path $folder ('Lilt-' + [guid]::NewGuid().ToString('N') + '.tmp')
    Copy-Item -LiteralPath $source -Destination $staged
    try {
        if (Test-Path -LiteralPath $target) {
            $instances = Get-Process -Name Lilt -ErrorAction SilentlyContinue | Where-Object {
                $liltPaths -contains $_.Path -and $_.SessionId -eq (Get-Process -Id $PID).SessionId
            }
            foreach ($instance in $instances) {
                if (!$Launch) { throw 'Quit the installed widget before updating, or use -Launch to restart it.' }
                $instance.Kill()
                if (!$instance.WaitForExit(5000)) { throw 'Could not close the installed widget for update.' }
            }
            [IO.File]::Replace($staged, $target, (Join-Path $folder 'Lilt.previous.exe'))
        } else { [IO.File]::Move($staged, $target) }
    } finally { if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged } }
}
$shortcut.TargetPath = $target
$shortcut.WorkingDirectory = $folder
$shortcut.IconLocation = "$target,0"
$shortcut.Description = 'Spotify now playing and synchronized lyrics'
$shortcut.Save()
$verified = $shell.CreateShortcut($link)
if ($verified.TargetPath -ne $target -or !(Test-Path -LiteralPath $link)) { throw 'Shortcut verification failed.' }
Write-Output "Installed executable: $target"
Write-Output "Verified shortcut: $link"
if ($Launch) {
    Start-Process -FilePath $link
    Start-Sleep -Seconds 3
    $running = Get-Process Lilt -ErrorAction SilentlyContinue | Where-Object { $liltPaths -contains $_.Path -and (Get-LiltExecutableHash $_.Path) -eq $sourceHash }
    if (!$running -or !$running.Responding) { throw 'The installed application did not respond after launch.' }
    $running | Select-Object Id,Responding,MainWindowTitle,Path | Format-List
}
