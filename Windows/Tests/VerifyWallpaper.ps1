param([string]$Package=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64'),[string]$TemporaryParent)
$ErrorActionPreference='Stop'
$Package=(Resolve-Path -LiteralPath $Package).Path
$qaParent=if($TemporaryParent){(Resolve-Path -LiteralPath $TemporaryParent).Path.TrimEnd('\')}else{(Split-Path -Parent $Package).TrimEnd('\')}
$qa=Join-Path $qaParent ('DogSC-wallpaper-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory $qa
function VerifyPixel([string]$point,[string]$offset,[int]$channel){
    $raw=Join-Path $qa 'pixel.raw'
    & $ff -v error -y -ss $offset -i $result -vf ("crop=2:2:"+$point+",scale=1:1") -frames:v 1 -pix_fmt rgb24 -f rawvideo $raw
    if($LASTEXITCODE){throw 'Sampling failed'}
    $rgb=[IO.File]::ReadAllBytes($raw)
    if($rgb.Count -ne 3){throw 'Missing frame'}
    if($channel -ge 0){
        if($rgb[$channel] -lt 180 -or $rgb[(2-$channel)] -gt 45){throw "Incorrect wallpaper at ${offset}s / $point ($rgb)"}
    }elseif(($rgb|Measure-Object -Maximum).Maximum -gt 30){throw "Main track covered by wallpaper ($rgb)"}
}
try{
    $ff=Join-Path $Package 'ffmpeg.exe'
    $main=Join-Path $qa 'main.mp4';$back=Join-Path $qa 'wallpaper.mp4';$result=Join-Path $qa 'with-wallpaper.mp4'
    & $ff -v error -f lavfi -i 'color=black:s=128x96:r=30:d=2' -c:v libx264 $main
    if($LASTEXITCODE){throw 'Source fixture failed'}
    & $ff -v error -f lavfi -i 'color=red:s=96x96:r=30:d=0.5' -f lavfi -i 'color=blue:s=96x96:r=30:d=0.5' -filter_complex '[0:v][1:v]concat=n=2:v=1:a=0' -c:v libx264 $back
    if($LASTEXITCODE){throw 'Wallpaper fixture failed'}
    $json=Join-Path $qa 'project.json'
    $model=@{version=28;media=@{screen=@{relativePath='main.mp4'}};canvas=@{padding=216;screenFrame='windowLight';screenFrameTitle='test';backgroundSource=@{kind='projectVideo';relativePath='wallpaper.mp4'}};timeline=@{sourceSequence=@{kind='edited';segments=@(@{sourceStart=0;sourceDuration=2})}}}
    [IO.File]::WriteAllText($json,($model|ConvertTo-Json -Depth 9))
    $app=[Reflection.Assembly]::LoadFrom((Join-Path $Package 'DogSC.exe'))
    $project=$app.GetType('DogSC.MacProject').GetMethod('Import').Invoke($null,[object[]]@([string]$json,$null))
    if($project.Effects.BackgroundFile -ne $back -or $project.Effects.Mockup -ne 'windowLight'){throw 'Import did not preserve background and mockup'}
    $callback=[Action[string]]{param($s)}
    $app.GetType('DogSC.EditorRender').GetMethod('Export').Invoke($null,[object[]]@($project,[string]$result,$callback))
    VerifyPixel '4:4' '0.2' 0
    VerifyPixel '4:4' '0.7' 2
    VerifyPixel '4:4' '1.2' 0
    VerifyPixel '4:4' '1.7' 2
    VerifyPixel '64:48' '1.7' -1
    'PASS Mac project video wallpaper import, silent looping background and foreground composition.'
}finally{
    $resolved=(Resolve-Path -LiteralPath $qa).Path
    if([IO.Path]::GetDirectoryName($resolved) -eq $qaParent -and [IO.Path]::GetFileName($resolved).StartsWith('DogSC-wallpaper-')){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
