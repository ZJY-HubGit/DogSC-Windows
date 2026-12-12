param([string]$Package=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64'))
$ErrorActionPreference='Stop'
$Package=(Resolve-Path $Package).Path
$qa=Join-Path ([IO.Path]::GetTempPath()) ('DogSC-motion-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory $qa
$ff=Join-Path $Package 'ffmpeg.exe'
function RGB($file,$t) {
    $raw=Join-Path $qa 'sample.rgb'
    & $ff -v error -y -ss $t -i $file -frames:v 1 -pix_fmt rgb24 -f rawvideo $raw
    if($LASTEXITCODE){throw 'Frame decode failed'}
    return ,([IO.File]::ReadAllBytes($raw))
}
function Difference($left,$right) {
    $sum=0.0
    for($i=0;$i -lt $left.Length;$i+=11){$sum+=[Math]::Abs(([int]$left[$i])-([int]$right[$i]))}
    return $sum/($left.Length/11)
}
try {
    $null=[Reflection.Assembly]::LoadFrom((Join-Path $Package 'DogSC.exe'))
    $screen=Join-Path $qa 'screen.mp4'
    $camera=Join-Path $qa 'camera.mp4'
    & $ff -v error -f lavfi -i 'smptebars=s=480x270:r=30:d=2.4' -c:v libx264 -pix_fmt yuv420p $screen
    & $ff -v error -f lavfi -i 'color=yellow:s=160x90:r=30:d=2.4' -c:v libx264 -pix_fmt yuv420p $camera
    $s=New-Object DogSC.EffectsSettings
    $s.Padding=12; $s.Radius=20; $s.Shadow=$true; $s.Border=3; $s.Background='#113322'
    $k=New-Object DogSC.SceneKey
    $k.Start=.2; $k.Duration=1.2; $k.Enter=.35; $k.Return=.4; $k.Scale=1.04; $k.RotationX=17; $k.RotationY=-23; $k.RotationZ=4; $k.Focus=1; $k.FocusSize=.28; $k.Blur=.9; $k.Dimming=.5
    $s.SceneKeys.Add($k)
    $c=New-Object DogSC.SceneKey
    $c.Track=1; $c.Start=.4; $c.Duration=.8; $c.Enter=.3; $c.Return=.4; $c.Camera.Shape=2; $c.Camera.Size=.5; $c.Camera.X=.15; $c.Camera.Y=.2; $c.Camera.Opacity=.8
    $s.SceneKeys.Add($c)
    $l=New-Object DogSC.EffectLayer
    $l.Type='Video'; $l.File=$camera; $l.IsCamera=$true; $l.Width=20; $l.X=83; $l.Y=82; $l.Volume=0; $s.Layers.Add($l)
    $all=Join-Path $qa 'motion.mp4'; $only=Join-Path $qa 'screen-motion.mp4'; $sharp=Join-Path $qa 'sharp.mp4'
    [DogSC.EffectsRender]::Apply($screen,$all,$s,$qa,$null,'libx264',18)
    $s.Layers.Clear(); [DogSC.EffectsRender]::Apply($screen,$only,$s,$qa,$null,'libx264',18)
    $k.Focus=0; [DogSC.EffectsRender]::Apply($screen,$sharp,$s,$qa,$null,'libx264',18)
    $first=RGB $only '0'; $tilt=RGB $only '0.83'; $back=RGB $only '2.16'
    $cam=RGB $all '0.83'; $plain=RGB $sharp '0.83'
    $tilted=Difference $first $tilt; $returned=Difference $first $back
    $focused=Difference $tilt $plain; $cameraDifference=Difference $cam $tilt
    if($tilted -lt 7 -or $returned -gt 2 -or $focused -lt 1 -or $cameraDifference -lt 1){throw "Render mismatch, tilt=$tilted return=$returned focus=$focused camera=$cameraDifference"}
    "Scene: tilt=$tilted, return=$returned, focus=$focused, camera=$cameraDifference"
} finally {
    $full=[IO.Path]::GetFullPath($qa)
    if([IO.Path]::GetDirectoryName($full) -eq [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -and [IO.Path]::GetFileName($full) -like 'DogSC-motion-*'){Remove-Item -LiteralPath $full -Recurse -Force}
}

