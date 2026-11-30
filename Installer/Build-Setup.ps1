param([string]$Compiler = 'makensis.exe')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root 'dist'
New-Item -Path $output -ItemType Directory -Force | Out-Null

$stage = Join-Path ([IO.Path]::GetTempPath()) ('4fmusicbox-setup-build-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($stage) | Out-Null
$project = Join-Path $root 'src/4FMusicBox.csproj'
& dotnet publish $project -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -o $stage
if ($LASTEXITCODE -ne 0) { throw 'Application publish failed.' }

$payload = Join-Path $stage 'LOL-Voice.exe'
$installer = Join-Path $output 'LOL-Voice-Setup.exe'
& $Compiler /INPUTCHARSET UTF8 "/DPAYLOAD=$payload" "/DOUTPUT=$installer" (Join-Path $PSScriptRoot 'Setup.nsi')
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }

Get-Item -LiteralPath $installer | Select-Object FullName,Length
