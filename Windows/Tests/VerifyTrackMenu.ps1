param(
    [Parameter(Mandatory=$true)][string]$App,
    [string]$Media,
    [string]$Screenshots,
    [switch]$Also96Dpi
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$name='.qa-trackmenu-'+[Guid]::NewGuid().ToString('N')
$dir=Join-Path $root $name
$null=New-Item -ItemType Directory -Path $dir
$previousPath=$env:PATH
try {
    $appPath=(Resolve-Path -LiteralPath $App).Path
    $package=Join-Path $root 'DogSC-Windows-x64'
    $env:PATH=$package+';'+$env:PATH
    if($Media){$movie=(Resolve-Path -LiteralPath $Media).Path}
    else{
        $movie=Join-Path $dir 'synthetic.mp4'
        & (Join-Path $package 'ffmpeg.exe') -hide_banner -loglevel error -f lavfi -i 'testsrc2=size=640x360:rate=30:duration=8' -f lavfi -i 'sine=frequency=440:duration=8' -c:v libx264 -threads 2 -pix_fmt yuv420p -c:a aac $movie
        if($LASTEXITCODE){throw 'Could not generate the synthetic video'}
    }
    $framework=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $manifest=Join-Path (Split-Path -Parent $PSScriptRoot) 'app.manifest'
    $modes=@('native')
    if($Also96Dpi){$modes+= '96dpi'}
    if($Screenshots){$null=[IO.Directory]::CreateDirectory($Screenshots);$art=(Resolve-Path -LiteralPath $Screenshots).Path}
    foreach($mode in $modes){
        $testManifest=$manifest
        if($mode -eq '96dpi'){
            # Windows virtualizes this test process only. The active display's scaling stays intact.
            $testManifest=Join-Path $dir '96dpi.manifest'
            $xml=[IO.File]::ReadAllText($manifest).Replace('>true/pm<','>false<').Replace('>PerMonitorV2<','>unaware<')
            [IO.File]::WriteAllText($testManifest,$xml,(New-Object Text.UTF8Encoding $false))
        }
        $test=Join-Path $dir ('VerifyTrackMenu-'+$mode+'.exe')
        & (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /langversion:5 /optimize+ /platform:x64 /target:exe "/win32manifest:$testManifest" "/out:$test" /r:System.Drawing.dll /r:System.Windows.Forms.dll (Join-Path $PSScriptRoot 'VerifyTrackMenu.cs')
        if($LASTEXITCODE){throw 'Could not compile track menu regression'}
        foreach($theme in 'light','dark'){
            $prefs=Join-Path $dir ($mode+'-'+$theme);$null=[IO.Directory]::CreateDirectory($prefs)
            $arguments=@($appPath,$prefs,$movie,$theme)
            if($art -and $mode -eq 'native'){$arguments+=$art}
            & $test @arguments
            if($LASTEXITCODE){throw "Track menu regression failed at $mode $theme"}
        }
    }
}finally{
    $env:PATH=$previousPath
    $absolute=[IO.Path]::GetFullPath($dir)
    if([IO.Path]::GetDirectoryName($absolute) -eq $root -and [IO.Path]::GetFileName($absolute) -eq $name -and (Test-Path -LiteralPath $absolute)){
        Remove-Item -LiteralPath $absolute -Recurse -Force
    }
}
