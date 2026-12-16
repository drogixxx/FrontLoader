# Builds the loader into "..\FrontLoader". Needs .NET SDK 8+ and the installed game.
param([Parameter(Mandatory)][string]$Game)
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot; $root = Split-Path $src; $out = Join-Path $root 'FrontLoader'
$data = Join-Path $Game 'data_GroundIn_windows_x86_64'

dotnet build (Join-Path $src 'Loader') -c Release -v q -nologo "-p:GameData=$data" "-p:LibDir=$src\lib"
if ($LASTEXITCODE) { throw 'Loader' }
New-Item -ItemType Directory -Force "$out\core", "$out\mods" | Out-Null
Copy-Item "$src\Loader\bin\Release\net8.0\FrontLoader.dll", "$src\Loader\bin\Release\net8.0\FrontLoader.xml", "$src\lib\*" "$out\core" -Force

$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Web.Extensions', 'System.IO.Compression', 'System.IO.Compression.FileSystem' | ForEach-Object { "-r:$fx\$_.dll" }
$csc = Get-ChildItem "$(Split-Path (Get-Command dotnet).Source)\sdk\*\Roslyn\bincore\csc.dll" | Select-Object -Last 1
dotnet $csc.FullName -noconfig -nostdlib+ -nologo -utf8output -optimize+ -langversion:latest -target:winexe "-win32manifest:$src\Launcher\app.manifest"  "-win32icon:$src\art\icon.ico" "-res:$src\art\icon.ico,icon.ico" "-res:$src\art\logo.png,logo.png" "-out:$out\FrontLoader.exe" $refs (Get-ChildItem "$src\Launcher\*.cs").FullName
if ($LASTEXITCODE) { throw 'Launcher' }
"OK: $out"
