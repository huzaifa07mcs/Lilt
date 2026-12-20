param([switch]$Tests, [switch]$Package)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
    $references = @('System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Xaml', 'System.Numerics', 'System.Numerics.Vectors',
        'System.Xml', 'System.Xml.Linq', 'System.Net.Http', 'System.Runtime.Serialization', 'System.Runtime', 'System.Runtime.WindowsRuntime', 'System.Runtime.InteropServices.WindowsRuntime',
        'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework') |
        ForEach-Object { '/r:' + (Join-Path $framework ($_ + '.dll')) }
    $contracts = 'Windows.Foundation','Windows.Media','Windows.Storage','Windows.System','Windows.UI','Windows.Graphics'
    $references += $contracts | ForEach-Object { '/r:' + (Join-Path $metadata ($_ + '.winmd')) }
    New-Item -ItemType Directory -Force dist | Out-Null
    $sources = (Get-ChildItem src\*.cs).FullName
    $compiler = Join-Path $framework csc.exe
    $references += '/resource:src\Widget.xaml,Widget.xaml'
    & $compiler /nologo /target:winexe /platform:anycpu /optimize+ /utf8output /codepage:65001 /win32manifest:app.manifest /win32icon:assets\Lilt.ico /out:dist\Lilt.exe @references @sources
    if ($LASTEXITCODE) { throw 'Widget compilation failed.' }
    if ($Tests) {
        & $compiler /nologo /target:exe /main:Lilt.Verification /optimize+ /codepage:65001 /win32manifest:app.manifest /out:dist\Lilt.Tests.exe @references @sources tests\Verification.cs
        if ($LASTEXITCODE) { throw 'Test compilation failed.' }
        & $compiler /nologo /target:exe /main:Lilt.LiveSpotify /optimize+ /codepage:65001 /win32manifest:app.manifest /out:dist\Lilt.LiveTest.exe @references @sources tests\LiveSpotify.cs
        if ($LASTEXITCODE) { throw 'Live Spotify test compilation failed.' }
    }
    if ($Package) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive = Join-Path $PSScriptRoot 'dist\Lilt-Windows.zip'
        $staged = Join-Path $PSScriptRoot ('dist\' + [guid]::NewGuid().ToString('N') + '.tmp')
        try {
            $zip = [IO.Compression.ZipFile]::Open($staged, 'Create')
            try {
                foreach ($file in @('dist\Lilt.exe', 'LICENSE')) {
                    $path = Join-Path $PSScriptRoot $file
                    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                        $zip, $path, [IO.Path]::GetFileName($file), 'Optimal') | Out-Null
                }
            } finally { $zip.Dispose() }
            Move-Item -LiteralPath $staged -Destination $archive -Force
            Get-Item -LiteralPath $archive | Select-Object FullName, Length
        } finally {
            if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged }
        }
    }
} finally { Pop-Location }
