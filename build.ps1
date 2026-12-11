param([switch]$TestPipe)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$dist = Join-Path $root 'dist'
$plugin = Join-Path $root 'plugin'
$null = New-Item -ItemType Directory -Force $dist
$sources = @(Get-ChildItem (Join-Path $root 'src\*.cs') -File | ForEach-Object FullName)
$flags = @('/nologo','/target:exe','/platform:x64','/optimize+','/warnaserror+','/codepage:65001','/r:System.Drawing.dll','/r:System.Web.Extensions.dll')
$exe = Join-Path $dist 'SoundpadDeck.exe'
& $csc @flags "/out:$exe" @sources
if ($LASTEXITCODE) { throw 'Plugin build failed' }
$tests = Join-Path $dist 'ActionTests.exe'
& $csc @flags "/out:$tests" /main:OpenDeckSoundpad.ActionTests @sources (Join-Path $root 'tests\ActionTests.cs')
if ($LASTEXITCODE) { throw 'Test build failed' }
if ($TestPipe) { & $tests --pipe } else { & $tests }
if ($LASTEXITCODE) { throw 'Tests failed' }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$manifest = Get-Content -LiteralPath (Join-Path $plugin 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$prefix = $manifest.UUID + '.sdPlugin/'
$version = $manifest.Version
$package = Join-Path $dist "Soundpad-OpenDeck-$version-Windows-x64.streamDeckPlugin"
$assets = @(Get-ChildItem -LiteralPath $plugin -File -Recurse)
function Write-Archive($path, $files) {
    $zip = [IO.Compression.ZipArchive]::new([IO.File]::Open($path, [IO.FileMode]::Create), [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entry.Value, $entry.Key)
        }
    } finally { $zip.Dispose() }
}
$entries = @{}
foreach ($f in $assets) { $entries[$prefix + $f.FullName.Substring($plugin.Length + 1).Replace('\','/')] = $f.FullName }
$entries[$prefix + $manifest.CodePath] = $exe
Write-Archive $package $entries
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $required = @('manifest.json', $manifest.CodePath, ($manifest.Icon+'.png'), ($manifest.CategoryIcon+'.png'), 'pi/inspector.js')
    foreach ($action in $manifest.Actions) {
        $required += $action.Icon + '.png'
        foreach ($state in $action.States) { $required += $state.Image + '.png' }
        if ($action.Controllers -contains 'Encoder') { $required += $action.Encoder.layout }
        if ($action.Controllers -contains 'Keypad') { $required += $action.PropertyInspectorPath }
    }
    foreach ($path in $required) {
        $entry = $zip.GetEntry($prefix + $path)
        if (!$entry -or !$entry.Length) { throw "Missing package asset: $path" }
    }
} finally { $zip.Dispose() }
$source = @{}
foreach ($f in @(Get-ChildItem (Join-Path $root 'src'),(Join-Path $root 'tests') -Recurse -File) + $assets + @(Get-Item (Join-Path $root 'build.ps1'),(Join-Path $root 'README.md'))) {
    $source[$f.FullName.Substring($root.Length + 1).Replace('\','/')] = $f.FullName
}
Write-Archive (Join-Path $dist "Soundpad-OpenDeck-$version-source.zip") $source
Write-Output "Verified $package"
