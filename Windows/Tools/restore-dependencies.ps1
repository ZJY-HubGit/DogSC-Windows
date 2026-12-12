#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$CacheDirectory,
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$windowsDir = Split-Path -Parent $PSScriptRoot
$projectDir = Split-Path -Parent $windowsDir
$depsDir = Join-Path $projectDir '.deps'
if (!$CacheDirectory) { $CacheDirectory = Join-Path $depsDir 'cache' }
$cachePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($CacheDirectory)
$null = [IO.Directory]::CreateDirectory($cachePath)
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Assert-Digest([string]$Path, [string]$Expected) {
    $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    if ($actual -ne $Expected) {
        throw "SHA256 mismatch for $Path. Expected $Expected, found $actual."
    }
}

function Find-Asset([string]$Name, [string]$Uri, [string]$Sha256) {
    $file = Join-Path $cachePath $Name
    if ([IO.File]::Exists($file)) {
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -eq $Sha256) { return $file }
        if ($Offline) { throw "Invalid cached SHA256 for $file. Replace it with the original file ($Sha256) or rerun online." }
        Write-Host "Cached $Name failed SHA256 verification. Fetching a verified replacement."
    }
    if ($Offline) { throw "Offline cache is missing $Name. Put the original file in $cachePath." }
    Write-Host "Downloading $Name"
    $part = Join-Path $cachePath ([IO.Path]::GetRandomFileName())
    try {
        Invoke-WebRequest -Uri $Uri -OutFile $part -UseBasicParsing
        Assert-Digest $part $Sha256
        try { [IO.File]::Move($part, $file) }
        catch [IO.IOException] {
            if (![IO.File]::Exists($file)) { throw }
            if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $Sha256) {
                $backup = Join-Path $cachePath ($Name + '.invalid-' + [Guid]::NewGuid().ToString('N'))
                [IO.File]::Replace($part, $file, $backup)
                Write-Host "Kept the previous file at $backup."
            }
        }
    } finally { if ([IO.File]::Exists($part)) { [IO.File]::Delete($part) } }
    return $file
}

function Write-Asset([IO.Stream]$InputStream, [string]$Destination) {
    $dir = [IO.Path]::GetDirectoryName($Destination)
    $null = [IO.Directory]::CreateDirectory($dir)
    $temp = Join-Path $dir ([IO.Path]::GetRandomFileName())
    try {
        $outputStream = [IO.File]::Open($temp, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try { $InputStream.CopyTo($outputStream) } finally { $outputStream.Dispose() }
        if ([IO.File]::Exists($Destination)) {
            if ((Get-FileHash -LiteralPath $temp).Hash -eq (Get-FileHash -LiteralPath $Destination).Hash) { return }
            # File.Replace requires a true null backup name (PowerShell 5.1 converts $null to "").
            [IO.File]::Replace($temp, $Destination, [System.Management.Automation.Language.NullString]::Value)
        } else { [IO.File]::Move($temp, $Destination) }
    } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
}

function Install-ZipAssets([string]$Archive, [string]$Prefix, [string]$Root, [string[]]$Names) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        $files = @{}
        foreach ($name in $Names) {
            $entry = $zip.GetEntry("$Prefix/$name")
            if ($null -eq $entry) { throw "$Archive does not contain $Prefix/$name." }
            $files[$name] = $entry
        }
        foreach ($name in $Names) {
            $stream = $files[$name].Open()
            try { Write-Asset $stream (Join-Path $Root $name) } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
}

function Install-Asset([string]$Name, [string]$Uri, [string]$Sha256, [string]$Root) {
    $dest = Join-Path $Root $Name
    if ([IO.File]::Exists($dest) -and (Get-FileHash -LiteralPath $dest).Hash -eq $Sha256) { return }
    $file = Find-Asset $Name $Uri $Sha256
    $stream = [IO.File]::OpenRead($file)
    try { Write-Asset $stream $dest } finally { $stream.Dispose() }
}

$ffName = 'ffmpeg-N-125875-g5d4d3bdc61-win64-gpl.zip'
$ffBase = 'https://github.com/yt-dlp/FFmpeg-Builds/releases/download/autobuild-2026-07-31-16-16'
$whisperBase = 'https://github.com/ggml-org/whisper.cpp/releases/download/v1.8.2'
$modelBase = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main'
$usbBase = 'https://github.com/RayrenSX/iPhoneMirror/releases/download/v1.8.3'
$usbName = 'iPhoneMirror-v1.8.3-win-x64.zip'
$fontBase = 'https://raw.githubusercontent.com/laogou717/dogsc/cac5ae55c34ea95197b2edba17fd0173bd688910/Resources/Fonts'
$fontDir = Join-Path $projectDir 'upstream/Resources/Fonts'

$securityProtocol = [Net.ServicePointManager]::SecurityProtocol
try {
    [Net.ServicePointManager]::SecurityProtocol = $securityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $ff = Find-Asset $ffName "$ffBase/$ffName" '47f131b7a83c9ddc5f25d50e890f2a40201a5402b8fdb8cb31f5dd6bd8e51e45'
    Install-ZipAssets $ff ([IO.Path]::GetFileNameWithoutExtension($ffName)) (Join-Path $depsDir 'ffmpeg') @('bin/ffmpeg.exe','bin/ffprobe.exe','LICENSE.txt')

    $whisper = Find-Asset 'whisper-bin-x64.zip' "$whisperBase/whisper-bin-x64.zip" 'b1514ebc099765e39fa37eb780b92a140a94c86bb0b3b3d98226b38825979732'
    $whisperDir = Join-Path $windowsDir 'WhisperRuntime'
    Install-ZipAssets $whisper 'Release' $whisperDir @('whisper-cli.exe','whisper.dll','ggml.dll','ggml-base.dll','ggml-cpu.dll')
    Install-Asset 'ggml-tiny-q5_1.bin' "$modelBase/ggml-tiny-q5_1.bin" '818710568da3ca15689e31a743197b520007872ff9576237bda97bd1b469c3d7' $whisperDir

    $usb = Find-Asset $usbName "$usbBase/$usbName" '97c5ded39a9437069cb24fd4ee59fe9775c1ebcf2700e3fd6305c9e424396bf0'
    Install-ZipAssets $usb ([IO.Path]::GetFileNameWithoutExtension($usbName)) (Join-Path $windowsDir 'IosRuntime') @(
        'iPhoneMirror.Core.dll','iPhoneMirror.Driver.exe','iPhoneMirror.UsbConfigurationSwitch.exe','libusb-1.0.dll','libusb0.dll',
        'LICENSE','DRIVER_DEPENDENCIES.md','THIRD_PARTY_NOTICES.md','licenses/libusb-win32-COPYING-LGPL.txt',
        'licenses/libusb-COPYING.txt','licenses/WPF-UI-LICENSE.md','licenses/WPF-UI-ThirdPartyNotices.txt'
    )
    $lines = @(Get-Content -LiteralPath (Join-Path $fontDir 'SHA256SUMS') | Where-Object { $_.Trim() })
    if ($lines.Count -ne 3) { throw 'Expected three font hashes in upstream/Resources/Fonts/SHA256SUMS.' }
    $seen = @{}
    foreach ($line in $lines) {
        if ($line -notmatch '^([a-f0-9]{64})\s+(AlibabaPuHuiTi-3-(?:55-Regular|65-Medium|75-SemiBold)\.otf)$') { throw 'Invalid font manifest entry.' }
        $digest = $Matches[1]
        $name = $Matches[2]
        if ($seen.ContainsKey($name)) { throw "Duplicate font manifest entry: $name." }
        $seen[$name] = $true
        Install-Asset $name "$fontBase/$name" $digest $fontDir
    }
} finally { [Net.ServicePointManager]::SecurityProtocol = $securityProtocol }
Write-Host 'Dependencies restored.'
