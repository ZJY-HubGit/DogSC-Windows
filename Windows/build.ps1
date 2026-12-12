param(
    [switch]$CompileOnly,
    [string]$FFmpegRoot
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$target = Join-Path $projectRoot 'DogSC-Windows-x64'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if(![IO.File]::Exists($compiler)){throw 'The x64 .NET Framework compiler is missing. Build on x64 Windows with .NET Framework 4.8 or later installed.'}
$systemDir=if([Environment]::Is64BitProcess){'System32'}else{'Sysnative'}
$metadataDir=Join-Path $env:WINDIR ($systemDir+'/WinMetadata')

if(!$CompileOnly){
    # Prefer the restored, matched pair over potentially unrelated programs on PATH.
    $restoredFFmpeg=Join-Path $projectRoot '.deps/ffmpeg'
    if(!$FFmpegRoot -and (Test-Path -LiteralPath $restoredFFmpeg -PathType Container)){$FFmpegRoot=$restoredFFmpeg}
    if(!$FFmpegRoot){
        $onPath=Get-Command ffmpeg.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if(!$onPath){throw 'FFmpeg was not found. Supply -FFmpegRoot with bin/ffmpeg.exe, bin/ffprobe.exe and LICENSE.txt.'}
        $FFmpegRoot=Split-Path -Parent (Split-Path -Parent $onPath.Source)
    }
    $FFmpegRoot=(Resolve-Path -LiteralPath $FFmpegRoot).Path
    $required=@(
        (Join-Path $FFmpegRoot 'bin/ffmpeg.exe'),(Join-Path $FFmpegRoot 'bin/ffprobe.exe'),(Join-Path $FFmpegRoot 'LICENSE.txt'),
        (Join-Path $projectRoot 'upstream/LICENSE')
    )
    foreach($file in 'AlibabaPuHuiTi-3-55-Regular.otf','AlibabaPuHuiTi-3-65-Medium.otf','AlibabaPuHuiTi-3-75-SemiBold.otf','LICENSE.txt'){
        $required+=Join-Path (Join-Path $projectRoot 'upstream/Resources/Fonts') $file
    }
    $runtimeFiles=[ordered]@{
        MotionRuntime=@('canvas_advanced.mjs','rive.wasm','design.html','LICENSE')
        WhisperRuntime=@('whisper-cli.exe','whisper.dll','ggml.dll','ggml-cpu.dll','ggml-base.dll','ggml-tiny-q5_1.bin','LICENSE-whisper.cpp.txt','LICENSE-model.txt')
        IosRuntime=@('iPhoneMirror.Core.dll','iPhoneMirror.UsbConfigurationSwitch.exe','iPhoneMirror.Driver.exe','libusb-1.0.dll','libusb0.dll','LICENSE','THIRD_PARTY_NOTICES.md','licenses/libusb-COPYING.txt','licenses/libusb-win32-COPYING-LGPL.txt')
    }
    foreach($group in $runtimeFiles.Keys){
        foreach($file in $runtimeFiles[$group]){$required+=Join-Path (Join-Path $PSScriptRoot $group) $file}
    }
    foreach($file in 'THIRD-PARTY.txt','zh-guide.txt','ai-help-zh.txt'){$required+=Join-Path $PSScriptRoot $file}
    $missing=@($required | Where-Object {![IO.File]::Exists($_)})
    if($missing.Count){throw ("Restore the release dependencies before a full build. Missing files:" + [Environment]::NewLine + ($missing -join [Environment]::NewLine))}
}
$null = New-Item -ItemType Directory -Force $target
$iconFile = Join-Path $PSScriptRoot 'DogSC.ico'
if (!(Test-Path -LiteralPath $iconFile)) {
    Add-Type -AssemblyName System.Drawing
    $master = [Drawing.Bitmap]::FromFile((Join-Path $projectRoot 'upstream/Resources/AppIconMaster.png'))
    $frames = foreach ($edge in 16,24,32,48,64,128,256) {
        $img = New-Object Drawing.Bitmap $edge,$edge
        $g = [Drawing.Graphics]::FromImage($img)
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.DrawImage($master,0,0,$edge,$edge)
        $m = New-Object IO.MemoryStream
        $img.Save($m,[Drawing.Imaging.ImageFormat]::Png)
        [PSCustomObject]@{Size=$edge;Data=$m.ToArray()}
        $m.Dispose()
        $g.Dispose()
        $img.Dispose()
    }
    $master.Dispose()
    $outIcon = New-Object IO.BinaryWriter ([IO.File]::Create($iconFile))
    try {
        $outIcon.Write([uint16]0); $outIcon.Write([uint16]1); $outIcon.Write([uint16]$frames.Count)
        $offset = 6 + 16 * $frames.Count
        foreach($frame in $frames) {
            $octet=[byte]($frame.Size % 256)
            $outIcon.Write($octet); $outIcon.Write($octet); $outIcon.Write([uint16]0)
            $outIcon.Write([uint16]1); $outIcon.Write([uint16]32)
            $outIcon.Write([uint32]$frame.Data.Length); $outIcon.Write([uint32]$offset)
            $offset += $frame.Data.Length
        }
        foreach($frame in $frames){$outIcon.Write([byte[]]$frame.Data)}
    } finally { $outIcon.Dispose() }
}
$refs = foreach ($lib in 'System','System.Core','System.Security','System.Windows.Forms','System.Drawing','System.Xml','System.Xaml','System.Web.Extensions','System.Net.Http','System.Design','WPF/WindowsBase','WPF/PresentationFramework','WPF/PresentationCore','WPF/WindowsFormsIntegration','WPF/System.Speech') {
    '/r:' + (Join-Path $framework ($lib+'.dll'))
}
$sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name).FullName
$faceRefs = @('/r:' + (Join-Path $framework 'System.Runtime.dll'))
foreach ($metadata in 'Windows.Foundation','Windows.Media','Windows.Graphics','Windows.Storage') {
    $winmd=Join-Path $metadataDir ($metadata+'.winmd')
    if(![IO.File]::Exists($winmd)){throw "Windows Runtime metadata was not found: $winmd"}
    $faceRefs += '/r:' + $winmd
}
& $compiler /nologo /codepage:65001 /langversion:5 /optimize+ /platform:x64 /target:winexe "/resource:$PSScriptRoot/MacIcons.tsv,MacIcons" "/resource:$projectRoot/upstream/Resources/en.lproj/Localizable.strings,English" "/win32icon:$iconFile" "/win32manifest:$PSScriptRoot/app.manifest" "/out:$target/DogSC.exe" $refs $faceRefs $sources
if($LASTEXITCODE -ne 0){throw "DogSC compilation failed ($LASTEXITCODE)"}
$bridgeSources=Join-Path $PSScriptRoot 'AppleCaptureHelper'
$iosDir=Join-Path $target 'ios-runtime'
$null=New-Item -ItemType Directory -Force $iosDir
$inputs=(Get-ChildItem -LiteralPath $bridgeSources -Filter '*.cs' -File | Sort-Object Name).FullName
& $compiler /nologo /codepage:65001 /langversion:5 /optimize+ /platform:x64 /target:exe /main:DogSC.AppleBridge "/out:$iosDir/DogSC.AppleBridge.exe" $refs $inputs
if($LASTEXITCODE -ne 0){throw "USB helper compilation failed ($LASTEXITCODE)"}
if($CompileOnly){return}
$notices=Join-Path $target 'Licenses'
$null=New-Item -ItemType Directory -Force $notices
foreach ($tool in 'ffmpeg','ffprobe'){
    $file=Join-Path $FFmpegRoot ('bin/'+$tool+'.exe')
    Copy-Item -LiteralPath $file -Destination $target -Force
}
Copy-Item -LiteralPath (Join-Path $FFmpegRoot 'LICENSE.txt') -Destination (Join-Path $notices 'FFmpeg-GPL.txt') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'upstream/LICENSE') -Destination (Join-Path $notices 'DogSC-MIT.txt') -Force
$portLicense=Join-Path $projectRoot 'LICENSE'
if(Test-Path -LiteralPath $portLicense -PathType Leaf){
    Copy-Item -LiteralPath $portLicense -Destination (Join-Path $notices 'DogSC-Windows-MIT.txt') -Force
}
foreach($pair in @(@('MotionRuntime','motion-runtime'),@('WhisperRuntime','whisper-runtime'),@('IosRuntime','ios-runtime'),@('AppleCaptureHelper','ios-runtime/BridgeSource'))){
    $sourceDirectory=Join-Path $PSScriptRoot $pair[0]
    $runtimeDirectory=Join-Path $target $pair[1]
    $null=New-Item -ItemType Directory -Force $runtimeDirectory
    $sourcePrefix=$sourceDirectory.TrimEnd('\','/')+[IO.Path]::DirectorySeparatorChar
    foreach($inputFile in Get-ChildItem -LiteralPath $sourceDirectory -Recurse -File){
        $relative=$inputFile.FullName.Substring($sourcePrefix.Length)
        if($pair[0] -eq 'IosRuntime' -and $relative -eq 'DogSC.AppleBridge.exe'){continue}
        $outputFile=Join-Path $runtimeDirectory $relative
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($outputFile))
        Copy-Item -LiteralPath $inputFile.FullName -Destination $outputFile -Force
    }
}
$fontDir=Join-Path $target 'fonts'
$null=New-Item -ItemType Directory -Force $fontDir
Get-ChildItem -LiteralPath (Join-Path $projectRoot 'upstream/Resources/Fonts') -File | Copy-Item -Destination $fontDir -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'THIRD-PARTY.txt') -Destination $notices -Force
$guideName=([string][char]0x4f7f)+[char]0x7528+[char]0x8bf4+[char]0x660e+'.txt'
[IO.File]::WriteAllText((Join-Path $target $guideName),[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'zh-guide.txt')),(New-Object Text.UTF8Encoding $true))
[IO.File]::WriteAllText((Join-Path $target ('AI'+$guideName)),[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'ai-help-zh.txt')),(New-Object Text.UTF8Encoding $true))
