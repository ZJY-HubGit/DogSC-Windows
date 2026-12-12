param([string]$Package=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64'))
$ErrorActionPreference='Stop'
$Package=(Resolve-Path -LiteralPath $Package).Path
$directory=Join-Path ([IO.Path]::GetTempPath()) ('DogSC-Probe-'+[Guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($directory)
$path=Join-Path $directory 'media.mp4'
$ff=Join-Path $Package 'ffmpeg.exe'
$app=[Reflection.Assembly]::LoadFrom((Join-Path $Package 'DogSC.exe'))
$probe=$app.GetType('DogSC.EditorRender').GetMethod('Probe')
try {
    & $ff -v error -f lavfi -i 'color=s=96x64:r=30:d=1' -c:v libx264 $path
    if($LASTEXITCODE){throw 'Could not create fixture'}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $first=$probe.Invoke($null,[object[]]@([string]$path))
    $cold=$watch.Elapsed.TotalMilliseconds
    $watch.Restart()
    for($i=0;$i -lt 15;$i++){
        $next=$probe.Invoke($null,[object[]]@([string]$path))
        if(![object]::ReferenceEquals($first,$next)){throw 'File was probed more than once'}
    }
    $warm=$watch.Elapsed.TotalMilliseconds
    & $ff -y -v error -f lavfi -i 'color=s=160x90:r=30:d=2' -c:v libx264 $path
    if($LASTEXITCODE){throw 'Could not replace fixture'}
    $changed=$probe.Invoke($null,[object[]]@([string]$path))
    if($changed.Width -ne 160 -or $changed.Duration -ne 2){throw 'Replaced file returned stale metadata'}
    $valid=[IO.File]::ReadAllBytes($path)
    $timestamp=[IO.File]::GetLastWriteTimeUtc($path).AddMinutes(1)
    [IO.File]::WriteAllBytes($path,(New-Object byte[] $valid.Length))
    [IO.File]::SetLastWriteTimeUtc($path,$timestamp)
    $failed=$false
    try{$null=$probe.Invoke($null,[object[]]@([string]$path))}catch{$failed=$true}
    if(!$failed){throw 'Corrupt file unexpectedly accepted'}
    [IO.File]::WriteAllBytes($path,$valid)
    [IO.File]::SetLastWriteTimeUtc($path,$timestamp)
    if($probe.Invoke($null,[object[]]@([string]$path)).Width -ne 160){throw 'Failed probe prevented retry'}
    [IO.File]::Delete($path)
    $failed=$false
    try{$null=$probe.Invoke($null,[object[]]@([string]$path))}catch{$failed=$true}
    if(!$failed){throw 'Deleted media was treated as present'}
    'PASS media reuse, replacement, same-size retry and deletion. Cold {0:N1} ms, 15 cache hits {1:N1} ms.' -f $cold,$warm
} finally {
    if([IO.File]::Exists($path)){[IO.File]::Delete($path)}
    [IO.Directory]::Delete($directory)
}
