param([string]$PortableFolder = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'DogSC-Windows-x64'))
$ErrorActionPreference = 'Stop'
$source = Split-Path $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$testDirectory = Join-Path ([IO.Path]::GetTempPath()) ('DogSC-capture-save-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $testDirectory
try {
    foreach ($name in 'ffmpeg.exe','ffprobe.exe') { Copy-Item -LiteralPath (Join-Path $PortableFolder $name) -Destination $testDirectory }
    $executable = Join-Path $testDirectory 'Save.exe'
    $sources = foreach($name in 'CaptureNative','CaptureAudio','CaptureDesktop','CaptureMedia','CaptureLiveAudio') { Join-Path $source ($name+'.cs') }
    & $compiler /nologo /platform:x64 /target:exe /codepage:65001 /main:DogSC.VerifyCaptureSave /optimize+ "/win32manifest:$source/app.manifest" "/out:$executable" /r:System.Drawing.dll /r:System.Windows.Forms.dll $sources (Join-Path $PSScriptRoot 'VerifyCaptureSave.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Capture save test compilation failed.' }
    & $executable $testDirectory
    if ($LASTEXITCODE -ne 0) { throw 'Capture save verification failed.' }
} finally {
    $resolved = (Resolve-Path -LiteralPath $testDirectory).Path
    $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($resolved) -eq $temp -and [IO.Path]::GetFileName($resolved) -like 'DogSC-capture-save-*') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}



