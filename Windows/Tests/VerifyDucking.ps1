param([string]$Package=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64'))
$ErrorActionPreference='Stop'
$Package=(Resolve-Path -LiteralPath $Package).Path
$parent=(Split-Path -Parent $Package).TrimEnd('\');$name='DogSC-mix-'+[guid]::NewGuid().ToString('N');$qa=Join-Path $parent $name
$null=New-Item -ItemType Directory $qa
try{
    $ff=Join-Path $Package 'ffmpeg.exe';$source=Join-Path $qa 'silent.mp4';$music=Join-Path $qa 'tone.wav'
    & $ff -v error -f lavfi -i 'color=c=black:s=128x96:d=4:r=30' -c:v libx264 $source
    if($LASTEXITCODE){throw 'Video fixture error'}
    & $ff -v error -f lavfi -i 'sine=frequency=440:duration=4:sample_rate=48000' $music
    if($LASTEXITCODE){throw 'Music fixture error'}
    $app=[Reflection.Assembly]::LoadFrom((Join-Path $Package 'DogSC.exe'))
    $p=New-Object DogSC.EditorProject;$clip=New-Object DogSC.EditorClip;$clip.File=$source;$clip.End=4;$p.Clips.Add($clip)
    $layer=New-Object DogSC.EffectLayer;$layer.Type='Audio';$layer.File=$music;$layer.Start=0;$layer.Duration=4;$layer.Duck=$true
    $p.Effects.Layers.Add($layer);$p.Effects.SubtitleText="1`n00:00:01,000 --> 00:00:03,000`nspeech"
    $outPath=Join-Path $qa 'mix.m4a'
    $app.GetType('DogSC.EditorRender').GetMethod('Export').Invoke($null,[object[]]@($p.PSObject.BaseObject,[string]$outPath,[Action[string]]{param($s)}))
    $raw=Join-Path $qa 'samples.raw'; & $ff -v error -i $outPath -vn -ac 1 -ar 48000 -f s16le $raw
    if($LASTEXITCODE){throw 'Audio did not decode'}
    $pcm=[IO.File]::ReadAllBytes($raw)
    function Rms([double]$pos){
        $sum=0.0;$start=[int](48000*$pos);for($i=$start;$i -lt $start+9600;$i++){$s=[BitConverter]::ToInt16($pcm,2*$i);$sum+=[double]$s*$s}
        [Math]::Sqrt($sum/9600)
    }
    $base=Rms .3;$speech=(Rms 1.8)/$base;$restored=(Rms 3.6)/$base
    if([Math]::Abs($speech-.30) -gt .035 -or [Math]::Abs($restored-1) -gt .035){throw "Unexpected mix relative levels $speech, $restored"}
    "PASS subtitle-timed music level $([Math]::Round($speech,3)), restoration $([Math]::Round($restored,3))."
}finally{
    $resolved=(Resolve-Path -LiteralPath $qa).Path
    if([IO.Path]::GetDirectoryName($resolved) -eq $parent -and [IO.Path]::GetFileName($resolved) -eq $name){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
