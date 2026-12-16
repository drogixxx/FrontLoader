# Builds and packs a clean archive for sharing: no logs, no personal paths, only the example mods.
param([Parameter(Mandatory)][string]$Game)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\build.ps1" -Game $Game
$root = Split-Path $PSScriptRoot; $from = Join-Path $root 'FrontLoader'
$stage = Join-Path $env:TEMP ('frontloader-' + [guid]::NewGuid().ToString('N')); $to = Join-Path $stage 'FrontLoader'
New-Item -ItemType Directory $to, "$to\mods" | Out-Null
Copy-Item "$from\FrontLoader.exe" $to
Get-ChildItem $from -Directory | Where-Object Name -notin 'mods' | Copy-Item -Destination $to -Recurse
Get-ChildItem $from -File -Filter '*.txt' | Where-Object { $_.Name -ne 'log.txt' -and $_.Length -lt 100KB } | Copy-Item -Destination $to
'example-code', 'example-picture' | ForEach-Object { Copy-Item "$from\mods\$_" "$to\mods" -Recurse }
'core\cache', 'core\game.txt', 'core\fatal.txt', 'core\lang.txt', 'core\GamePath.props', 'mods\example-code\config.json' | ForEach-Object { if (Test-Path "$to\$_") { Remove-Item "$to\$_" -Recurse -Force } }
Get-ChildItem $to -Recurse -Directory | Where-Object Name -in 'bin', 'obj' | Remove-Item -Recurse -Force
[IO.File]::WriteAllText("$to\mods.json", '{"order":["example-picture","example-code"],"disabled":["example-picture","example-code"]}')
$zip = Join-Path $root 'FrontLoader-1.4.1.zip'
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$z = [IO.Compression.ZipFile]::Open($zip, 'Create', [Text.Encoding]::UTF8)
Get-ChildItem $stage -Recurse -File | ForEach-Object {
  [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $_.FullName, $_.FullName.Substring($stage.Length + 1).Replace('\', '/')) }
$z.Dispose()
Remove-Item $stage -Recurse -Force
"OK: $zip"
