param(
    [string]$Package=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64'),
    [string]$App,
    [switch]$ExercisePreview
)
$ErrorActionPreference='Stop'
$Package=(Resolve-Path -LiteralPath $Package).Path
if(!$App){$App=Join-Path $Package 'DogSC.exe'}
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $App).Path)
$ff=Join-Path $Package 'ffmpeg.exe'
$beforePath=$env:PATH
$env:PATH=$Package+';'+$env:PATH
$root=(Split-Path -Parent $Package)
$name='.camera-beauty-test-'+[Guid]::NewGuid().ToString('N')
$dir=Join-Path $root $name
$null=New-Item -ItemType Directory -Path $dir
function Invoke-FF([string[]]$Options) {
    & $ff -v error -y @Options
    if($LASTEXITCODE){throw "FFmpeg failed ($LASTEXITCODE)"}
}
function Stats($ref,$adjusted,$smooth,$x0,$y0,$x1,$y1) {
    $change=0.0;$distance=0.0;$oldTexture=0.0;$newTexture=0.0;$count=0
    for($y=$y0;$y -lt $y1;$y+=2){for($x=$x0;$x -lt $x1;$x+=2){
        $index=3*(320*$y+$x)
        for($k=$index;$k -lt $index+3;$k++){
            $delta=[int]$adjusted[$k]-[int]$ref[$k];$change+=$delta;$distance+=[Math]::Abs($delta)
            $oldTexture+=[Math]::Abs([int]$ref[$k]-[int]$ref[$k+3])
            $newTexture+=[Math]::Abs([int]$smooth[$k]-[int]$smooth[$k+3]);$count++
        }
    }}
    [PSCustomObject]@{Lift=$change/$count;Difference=$distance/$count;Before=$oldTexture/$count;After=$newTexture/$count}
}
try {
    # Official US Navy portrait of Grace Hopper, distributed in Matplotlib v3.10.0:
    # https://github.com/matplotlib/matplotlib/blob/v3.10.0/lib/matplotlib/mpl-data/sample_data/grace_hopper.jpg
    $photo=Join-Path $PSScriptRoot 'Fixtures/grace_hopper.jpg'
    if((Get-FileHash -LiteralPath $photo).Hash -ne 'A8CA6D734765703B09728AB47FE59F473D93AE3967FC24C7C0288C3C7ADB7130'){throw 'Portrait fixture has changed'}
    $face=Join-Path $dir 'face.mp4';$screen=Join-Path $dir 'screen.mp4'
    Invoke-FF @('-loop','1','-i',$photo,'-vf','scale=256:-2,pad=320:320:(ow-iw)/2:(oh-ih)/2:0xB98E78','-t','1','-r','24','-c:v','libx264','-crf','10','-pix_fmt','yuv420p',$face)
    Invoke-FF @('-f','lavfi','-i','color=black:s=320x320:r=24:d=1','-c:v','libx264','-pix_fmt','yuv420p',$screen)
    $mac=Join-Path $dir 'project.json'
    [IO.File]::WriteAllText($mac,'{"version":28,"timeline":{"sourceSequence":{"kind":"edited","segments":[{"sourceStart":0,"sourceDuration":1}]}},"media":{"screen":{"relativePath":"screen.mp4"},"camera":{"relativePath":"face.mp4"}},"camera":{"beauty":{"smoothing":0.35,"whitening":0.8}}}')
    $project=$assembly.GetType('DogSC.MacProject').GetMethod('Import').Invoke($null,[object[]]@($mac.psobject.BaseObject,$null))
    $native=Join-Path $dir 'converted.dogscwin';$project.Save($native);$project=[DogSC.EditorProject]::Load($native)
    $camera=$project.Effects.Layers[0]
    if(!$camera.IsCamera -or $camera.CameraSmoothing -ne .35 -or $camera.CameraWhitening -ne .8){throw 'Mac and Windows project round-trip lost camera beauty settings'}
    $l=New-Object DogSC.EffectLayer;$l.IsCamera=$true;$l.Fill=$true;$l.Volume=0;$l.File=$face
    $s=New-Object DogSC.EffectsSettings;$s.Layers.Add($l)
    $frames=@{}
    foreach($effect in @(@('original',0,0),@('adjusted',1,1),@('smooth',1,0))){
        $l.CameraSmoothing=$effect[1];$l.CameraWhitening=$effect[2]
        $video=Join-Path $dir ($effect[0]+'.mp4')
        [DogSC.EffectsRender]::Apply($screen,$video,$s,$dir,$null,'libx264',0)
        $raw=Join-Path $dir 'frame.rgb'
        Invoke-FF @('-ss','0.5','-i',$video,'-frames:v','1','-pix_fmt','rgb24','-f','rawvideo',$raw)
        $frames[$effect[0]]=[IO.File]::ReadAllBytes($raw)
    }
    $skin=Stats $frames.original $frames.adjusted $frames.smooth 110 70 207 175
    $background=Stats $frames.original $frames.adjusted $frames.smooth 3 20 29 290
    $uniform=Stats $frames.original $frames.adjusted $frames.smooth 88 213 207 287
    if($skin.Lift -lt 3 -or $skin.After -ge $skin.Before*.98 -or $background.Difference -gt .5 -or $uniform.Difference -gt .5){
        throw "Face effect did not stay within the expected regions. Skin $skin Background $background Uniform $uniform"
    }
    "Face lift $($skin.Lift.ToString('F2')), texture $($skin.Before.ToString('F2')) to $($skin.After.ToString('F2')), background difference $($background.Difference.ToString('F2')), uniform difference $($uniform.Difference.ToString('F2'))"
    if($ExercisePreview){
        if([threading.thread]::CurrentThread.ApartmentState -ne 'STA'){throw 'Run preview checks with Windows PowerShell -STA'}
        Add-Type -AssemblyName PresentationFramework
        $movie=New-Object Windows.Controls.MediaElement
        $movie.LoadedBehavior='Manual';$movie.UnloadedBehavior='Manual';$movie.ScrubbingEnabled=$true
        $type=$assembly.GetType('DogSC.CameraBeautyPreview')
        $ctor=$type.GetConstructors([Reflection.BindingFlags]'Instance,NonPublic')[0]
        $view=$ctor.Invoke([object[]]@($movie.psobject.BaseObject))
        $update=$type.GetMethod('UpdateFrame',[Reflection.BindingFlags]'Instance,NonPublic')
        $window=New-Object Windows.Window
        $window.Width=350;$window.Height=370;$window.Title='DogSC camera preview test';$window.Content=$view
        $clock=[Diagnostics.Stopwatch]::StartNew();$state=@{Frames=0;Last=$null;Off=$false}
        $timer=New-Object Windows.Threading.DispatcherTimer;$timer.Interval=[TimeSpan]::FromMilliseconds(100)
        $timer.Add_Tick({
            if($clock.Elapsed.TotalSeconds -gt 12){$timer.Stop();$window.Close();return}
            $update.Invoke($view,[object[]]@($l.psobject.BaseObject,[double]$movie.Position.TotalSeconds,$true))
            if($state.Frames -eq 2){
                if(!$view.Children[1].Source){$state.Off=$true;$timer.Stop();$window.Close()}
                return
            }
            $img=$view.Children[1].Source
            if($img -and $img -ne $state.Last){
                $buf=New-Object byte[] ($img.PixelWidth*$img.PixelHeight*4);$img.CopyPixels($buf,$img.PixelWidth*4,0)
                $sum=0;for($i=3;$i -lt $buf.Length;$i+=28){$sum+=$buf[$i]}
                if($sum -gt 1000){$state.Frames++;$state.Last=$img
                    if($state.Frames -eq 1){$movie.Position=[TimeSpan]::FromSeconds(.10);$movie.Play()}
                    if($state.Frames -eq 2){$l.CameraSmoothing=0;$l.CameraWhitening=0}
                }
            }elseif($movie.Position.TotalSeconds -gt .75){$movie.Position=[TimeSpan]::FromSeconds(.04);$movie.Play()}
        })
        try{$movie.Source=New-Object Uri($face);$l.CameraWhitening=1;$movie.Play();$timer.Start();$null=$window.ShowDialog()}
        finally{$timer.Stop();$movie.Close()}
        if(!$state.Off){throw "Expected two painted skin masks across a seek, then immediate removal. Observed $($state.Frames)"}
        'Editor playback, seeking and disabling the beauty mask passed.'
    }
}finally{
    $env:PATH=$beforePath
    $full=[IO.Path]::GetFullPath($dir)
    if([IO.Path]::GetDirectoryName($full) -eq $root -and [IO.Path]::GetFileName($full) -eq $name -and [IO.Directory]::Exists($full)){
        Remove-Item -LiteralPath $full -Recurse -Force
    }
}
