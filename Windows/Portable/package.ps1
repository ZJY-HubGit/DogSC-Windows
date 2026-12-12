$ErrorActionPreference='Stop'
$windowsDir=Split-Path -Parent $PSScriptRoot
$root=Split-Path -Parent $windowsDir
$payload=Join-Path $root 'DogSC-Windows-x64'
foreach($name in 'DogSC.exe','ffmpeg.exe','ffprobe.exe','motion-runtime/rive.wasm','whisper-runtime/ggml-tiny-q5_1.bin','ios-runtime/DogSC.AppleBridge.exe','ios-runtime/iPhoneMirror.Core.dll'){
    if(!(Test-Path -LiteralPath (Join-Path $payload $name) -PathType Leaf)){throw "Build the full folder release first. Its payload is missing $name."}
}
# An isolated build directory permits concurrent builds and preserves the previous EXE on failure.
$stageName='.portable-build-'+[Guid]::NewGuid().ToString('N')
$stage=Join-Path $root $stageName
$null=New-Item -ItemType Directory -Path $stage
try{
    $archive=Join-Path $stage 'payload.zip'
    $marker=Join-Path $stage 'payload.id'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($payload,$archive,[IO.Compression.CompressionLevel]::Optimal,$false)
    [IO.File]::WriteAllText($marker,(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.Substring(0,24))
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $bootstrap=Join-Path $PSScriptRoot 'Portable.cs'
    $icon=Join-Path $windowsDir 'DogSC.ico'
    $manifest=Join-Path $windowsDir 'app.manifest'
    $name='DogSC-v0.2.1-Windows-x64.exe'
    $built=Join-Path $stage $name
    & $compiler /nologo /codepage:65001 /optimize+ /langversion:5 /platform:x64 /target:winexe /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll "/win32icon:$icon" "/win32manifest:$manifest" "/resource:$marker,version" "/resource:$archive,package" "/out:$built" $bootstrap
    if($LASTEXITCODE -ne 0){throw "Portable bootstrap compilation failed ($LASTEXITCODE)."}
    $out=Join-Path $root $name
    if([IO.File]::Exists($out)){[IO.File]::Replace($built,$out,(Join-Path $stage 'previous.exe'))}else{[IO.File]::Move($built,$out)}
    Get-Item -LiteralPath $out |Select-Object FullName,Length
}finally{
    $resolved=(Resolve-Path -LiteralPath $stage).Path
    if([IO.Path]::GetDirectoryName($resolved) -eq $root -and [IO.Path]::GetFileName($resolved) -eq $stageName){
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}


