# Runs from Windows/Tools in the extracted ZIP.
param([switch]$NoLaunch, [switch]$Offline, [string]$CacheDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$deps = Join-Path $root '.deps'
$restore = Join-Path $PSScriptRoot 'restore-dependencies.ps1'
$receipt = Join-Path $deps 'public-ready.json'
$build = (Get-FileHash -LiteralPath $restore -Algorithm SHA256).Hash
$managedCache = !$CacheDirectory
if ($managedCache) { $CacheDirectory = Join-Path $deps 'public-cache' }

$files = [ordered]@{}
function Add-Files($source, $destination, $names) {
    foreach ($name in $names) {
        $relative = if ($destination) { "$destination/$name" } else { $name }
        $files[$relative] = Join-Path (Join-Path $root $source) $name
    }
}
Add-Files '.deps/ffmpeg/bin' '' @('ffmpeg.exe','ffprobe.exe')
$files['Licenses/FFmpeg-GPL.txt'] = Join-Path $deps 'ffmpeg/LICENSE.txt'
Add-Files 'Windows/WhisperRuntime' 'whisper-runtime' @('whisper-cli.exe','whisper.dll','ggml.dll','ggml-base.dll','ggml-cpu.dll','ggml-tiny-q5_1.bin')
Add-Files 'Windows/IosRuntime' 'ios-runtime' @('iPhoneMirror.Core.dll','iPhoneMirror.Driver.exe','iPhoneMirror.UsbConfigurationSwitch.exe','libusb-1.0.dll','libusb0.dll')
$fonts = @('AlibabaPuHuiTi-3-55-Regular.otf','AlibabaPuHuiTi-3-65-Medium.otf','AlibabaPuHuiTi-3-75-SemiBold.otf')
Add-Files 'upstream/Resources/Fonts' 'fonts' $fonts

function Test-Ready {
    if (![IO.File]::Exists($receipt)) { return $false }
    try {
        $stamp = Get-Content -LiteralPath $receipt -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($stamp.restore -ne $build) { return $false }
        foreach ($name in $files.Keys) {
            $file = Get-Item -LiteralPath (Join-Path $root $name) -ErrorAction Stop
            if (!$file.Length -or $file.Length -ne $stamp.lengths.$name) { return $false }
        }
        return $true
    } catch { return $false }
}
function Publish-File($from, $to) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
    if ([IO.File]::Exists($to)) {
        $backup = $to + '.' + [guid]::NewGuid().ToString('N') + '.previous'
        [IO.File]::Replace($from,$to,$backup)
        [IO.File]::Delete($backup)
    } else { [IO.File]::Move($from,$to) }
}
function Clear-DownloadCache {
    if (!$managedCache -or !(Test-Path -LiteralPath $CacheDirectory -PathType Container)) { return }
    foreach ($archive in @('ffmpeg-N-125875-g5d4d3bdc61-win64-gpl.zip','whisper-bin-x64.zip','ggml-tiny-q5_1.bin','iPhoneMirror-v1.8.3-win-x64.zip')+$fonts) {
        [IO.File]::Delete((Join-Path $CacheDirectory $archive))
    }
    if (![IO.Directory]::EnumerateFileSystemEntries($CacheDirectory).GetEnumerator().MoveNext()) { [IO.Directory]::Delete($CacheDirectory) }
}

if (![Environment]::Is64BitProcess) { throw 'Use Start-DogSC.cmd on 64-bit Windows.' }
[void][IO.Directory]::CreateDirectory($deps)
try { $lock = [IO.File]::Open((Join-Path $deps 'public-setup.lock'),'OpenOrCreate','ReadWrite','None') }
catch [IO.IOException] { throw 'Another copy is preparing this folder, or the folder is read-only. Retry in a writable extracted folder.' }
try {
    if (!(Test-Ready)) {
        $missing = @('msvcp140.dll','vcruntime140.dll','vcruntime140_1.dll','vcomp140.dll') | Where-Object { ![IO.File]::Exists((Join-Path ([Environment]::SystemDirectory) $_)) }
        if ($missing) {
            throw ('Install the Microsoft Visual C++ x64 Redistributable, then run Start-DogSC.cmd again. https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist (' + ($missing -join ', ') + ')')
        }
        Write-Host 'Preparing DogSC. The first run downloads dependencies from pinned upstream locations and verifies their checksums.'
        & $restore -CacheDirectory $CacheDirectory -Offline:$Offline
        if (!$?) { throw 'Dependency preparation failed. Run Start-DogSC.cmd again to retry.' }
        $sizes = [ordered]@{}
        foreach ($name in $files.Keys) {
            $origin = Get-Item -LiteralPath $files[$name]
            if (!$origin.Length) { throw "Dependency has no data: $name" }
            $sizes[$name] = $origin.Length
        }
        foreach ($name in $files.Keys) { Publish-File $files[$name] (Join-Path $root $name) }
        # Keep small source/license records available to the restore script and beside the installed components.
        foreach ($docs in @(
            @('Windows/WhisperRuntime','whisper-runtime',@('SOURCES.txt','LICENSE-model.txt','LICENSE-whisper.cpp.txt')),
            @('Windows/IosRuntime','ios-runtime',@('LICENSE','DRIVER_DEPENDENCIES.md','THIRD_PARTY_NOTICES.md','licenses/libusb-COPYING.txt','licenses/libusb-win32-COPYING-LGPL.txt','licenses/WPF-UI-LICENSE.md','licenses/WPF-UI-ThirdPartyNotices.txt')),
            @('upstream/Resources/Fonts','fonts',@('README.md','LICENSE.txt','SHA256SUMS'))
        )) {
            foreach ($name in $docs[2]) {
                $origin = Join-Path (Join-Path $root $docs[0]) $name
                $dest = Join-Path (Join-Path $root $docs[1]) $name
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
                [IO.File]::Copy($origin,$dest,$true)
            }
        }
        $marker = $receipt + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
        [IO.File]::WriteAllText($marker,(@{restore=$build;lengths=$sizes} | ConvertTo-Json -Depth 3))
        Publish-File $marker $receipt
        Write-Host 'DogSC is ready. You can now open DogSC.exe offline.'
    }
    Clear-DownloadCache
} finally { $lock.Dispose() }
if (!$NoLaunch) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = Join-Path $root 'DogSC.exe'
    $start.WorkingDirectory = $root
    $start.UseShellExecute = $false
    [void][Diagnostics.Process]::Start($start)
}
