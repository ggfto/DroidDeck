# Compila as DLLs nativas de câmera virtual (DirectShow + Media Foundation) em x64
# e copia para DroidDeck/Platform/Camera/ para irem junto no build/publish Windows.
# Uso: .\scripts\build-native-camera.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$nativeDir = Join-Path $root 'native'
$buildDir = Join-Path $nativeDir 'build'
$outDir = Join-Path $root 'DroidDeck\Platform\Camera'

# Auto-detecta o gerador Visual Studio mais recente instalado (VS 2022, VS 2026, etc.).
cmake -S $nativeDir -B $buildDir -A x64
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

cmake --build $buildDir --config Release --parallel
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

New-Item -ItemType Directory -Force $outDir | Out-Null
Copy-Item (Join-Path $buildDir 'Release\DroidDeckCam.dll') $outDir -Force
Copy-Item (Join-Path $buildDir 'Release\DroidDeckMfCam.dll') $outDir -Force
Write-Host "Built and copied native camera DLLs to $outDir"
Get-ChildItem $outDir -Filter '*.dll' | Select-Object Name, Length, LastWriteTime
