# Build the small public distribution from explicit inputs; the offline self-extracting EXE is independent.
param([string]$Package, [string]$Output, [string]$Readme)
$ErrorActionPreference = 'Stop'
$windows = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent $windows
if (!$Package) { $Package = Join-Path $root 'DogSC-Windows-x64' }
if (!$Output) { $Output = Join-Path $root 'DogSC-v0.2.1-Windows-x64.zip' }
$packageRoot = (Resolve-Path -LiteralPath $Package).Path
$outputFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ([IO.Path]::GetExtension($outputFile) -ne '.zip') { throw 'Output must be a .zip file.' }
if ($Readme) { $Readme = (Get-Item -LiteralPath $Readme).FullName }
$parent = [IO.Path]::GetDirectoryName($outputFile)
[void][IO.Directory]::CreateDirectory($parent)
$stageName = '.public-build-' + [guid]::NewGuid().ToString('N')
$stage = Join-Path $parent $stageName
$app = Join-Path $stage 'content'
[void][IO.Directory]::CreateDirectory($app)
function Include-File($source, $relative) {
    $target = Join-Path $app $relative
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    [IO.File]::Copy($source,$target,$false)
}
try {
    Include-File (Join-Path $packageRoot 'DogSC.exe') 'DogSC.exe'
    Include-File (Join-Path $windows 'Tools/restore-dependencies.ps1') 'Windows/Tools/restore-dependencies.ps1'
    Include-File (Join-Path $PSScriptRoot 'Start-DogSC.ps1') 'Windows/Tools/Start-DogSC.ps1'
    $launcher = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Start-DogSC.cmd')) -replace '\r?\n',"`r`n"
    [IO.File]::WriteAllText((Join-Path $app 'Start-DogSC.cmd'),$launcher,[Text.Encoding]::ASCII)
    Include-File (Join-Path $root 'upstream/LICENSE') 'Licenses/DogSC-MIT.txt'
    Include-File (Join-Path $root 'LICENSE') 'LICENSE'
    Include-File (Join-Path $windows 'THIRD-PARTY.txt') 'Licenses/THIRD-PARTY.txt'
    Include-File (Join-Path $windows 'IosRuntime/LICENSE') 'ios-runtime/LICENSE'
    foreach ($name in 'AppleCaptureBridge.cs','AppleCaptureNative.cs','AppleCaptureWriter.cs') {
        Include-File (Join-Path $windows "AppleCaptureHelper/$name") "ios-runtime/BridgeSource/$name"
    }
    Include-File (Join-Path $PSScriptRoot 'build-bridge.ps1') 'ios-runtime/BridgeSource/build-bridge.ps1'
    & (Join-Path $app 'ios-runtime/BridgeSource/build-bridge.ps1')
    foreach ($name in 'design.html','canvas_advanced.mjs','rive.wasm','LICENSE','package.json') {
        Include-File (Join-Path $windows "MotionRuntime/$name") "motion-runtime/$name"
    }
    foreach ($name in 'SOURCES.txt','LICENSE-whisper.cpp.txt','LICENSE-model.txt') {
        Include-File (Join-Path $windows "WhisperRuntime/$name") "Windows/WhisperRuntime/$name"
    }
    foreach ($name in 'README.md','LICENSE.txt','SHA256SUMS') {
        Include-File (Join-Path $root "upstream/Resources/Fonts/$name") "upstream/Resources/Fonts/$name"
    }
    $guideName = ([string][char]0x4f7f)+[char]0x7528+[char]0x8bf4+[char]0x660e+'.txt'
    Include-File (Join-Path $windows 'zh-guide.txt') $guideName
    Include-File (Join-Path $windows 'ai-help-zh.txt') ('AI'+$guideName)
    Include-File (Join-Path $PSScriptRoot 'public-start.txt') 'START-HERE.txt'
    if ($Readme) { Include-File $Readme 'README.md' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Join-Path $stage 'release.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($app,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
    if ([IO.File]::Exists($outputFile)) {
        [IO.File]::Replace($zip,$outputFile,(Join-Path $stage 'previous.zip'))
    } else { [IO.File]::Move($zip,$outputFile) }
    Get-Item -LiteralPath $outputFile | Select-Object FullName,Length
} finally {
    $absolute = [IO.Path]::GetFullPath($stage)
    if ([IO.Path]::GetDirectoryName($absolute) -eq $parent -and [IO.Path]::GetFileName($absolute) -eq $stageName) {
        Remove-Item -LiteralPath $absolute -Recurse -Force
    }
}
