param([string]$App=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64/DogSC.exe'),[string]$Screenshots)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$name='.sidebar-test-'+[guid]::NewGuid().ToString('N');$dir=Join-Path $root $name
$null=New-Item -ItemType Directory -Path $dir
$savePath=$env:PATH
try{
    $package=Join-Path $root 'DogSC-Windows-x64';$env:PATH=$package+';'+$env:PATH
    $ff=Join-Path $package 'ffmpeg.exe';$movie=Join-Path $dir 'fixture.mp4'
    & $ff -v error -f lavfi -i 'testsrc2=size=320x180:rate=30:duration=2' -f lavfi -i 'sine=frequency=440:duration=2' -c:v libx264 -pix_fmt yuv420p -c:a aac $movie
    if($LASTEXITCODE){throw 'Fixture creation failed'}
    & $ff -v error -i $movie -frames:v 1 (Join-Path $dir 'poster.png')
    $fw=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $libs=foreach($lib in 'System','System.Core','System.Xaml','System.Windows.Forms','System.Drawing','WPF/WindowsBase','WPF/PresentationCore','WPF/PresentationFramework','WPF/WindowsFormsIntegration'){
        '/r:'+(Join-Path $fw ($lib+'.dll'))
    }
    $test=Join-Path $dir 'VerifySidebar.exe';$manifest=Join-Path (Split-Path -Parent $PSScriptRoot) 'app.manifest'
    & "$fw\csc.exe" /nologo /codepage:65001 /langversion:5 /target:exe /platform:x64 "/win32manifest:$manifest" "/out:$test" $libs (Join-Path $PSScriptRoot 'VerifySidebar.cs')
    if($LASTEXITCODE){throw 'Sidebar harness failed to compile'}
    $argv=@((Resolve-Path -LiteralPath $App).Path,$dir)
    if($Screenshots){$null=New-Item -ItemType Directory -Force -Path $Screenshots;$argv+=(Resolve-Path -LiteralPath $Screenshots).Path}
    & $test @argv
    if($LASTEXITCODE){throw "Sidebar test failed ($LASTEXITCODE)"}
}finally{
    $env:PATH=$savePath;$path=[IO.Path]::GetFullPath($dir)
    if([IO.Path]::GetDirectoryName($path) -eq $root -and [IO.Path]::GetFileName($path) -eq $name -and [IO.Directory]::Exists($path)){Remove-Item -LiteralPath $path -Recurse -Force}
}
