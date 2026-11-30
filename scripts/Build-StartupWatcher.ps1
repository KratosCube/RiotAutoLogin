param([Parameter(Mandatory)][string]$OutputPath)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$source = Join-Path $PSScriptRoot '../native/StartupWatcher.c'
$output = [IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Force (Split-Path $output) | Out-Null
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
if (!(Test-Path $vswhere)) { throw 'Building the native startup watcher requires Visual Studio C++ Build Tools (x64).' }
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$installation) { throw 'Install the Desktop development with C++ workload to build the native startup watcher.' }
$environment = Join-Path $installation 'VC/Auxiliary/Build/vcvars64.bat'
$object = [IO.Path]::ChangeExtension($output, '.obj')
# Only trusted build paths enter cmd. User application paths are never shell commands.
$command = 'call "' + $environment + '" >nul && cl.exe /nologo /W4 /WX /O1 /MT /std:c17 /DUNICODE /D_UNICODE "' + $source + '" /Fo"' + $object + '" /Fe"' + $output + '" /link /SUBSYSTEM:WINDOWS /DYNAMICBASE /NXCOMPAT /Brepro shell32.lib advapi32.lib'
& $env:ComSpec /d /s /c $command
if ($LASTEXITCODE -ne 0) { throw "Native startup watcher compilation failed ($LASTEXITCODE)." }
if (!(Test-Path $output)) { throw 'The startup watcher was not built.' }
