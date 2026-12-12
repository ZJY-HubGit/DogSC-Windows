param([Parameter(Mandatory=$true)][string]$App,[Parameter(Mandatory=$true)][string]$Fixture)
$ErrorActionPreference='Stop'
$exe=(Resolve-Path -LiteralPath $App).Path
$dir=(Resolve-Path -LiteralPath $Fixture).Path
$null=[Reflection.Assembly]::LoadFrom($exe)
$project=New-Object DogSC.EditorProject
$project.Fps=30
$project.CanvasAspect=16/9
$project.Effects.Padding=4
$project.Effects.Radius=12
$project.Effects.Shadow=$true
$project.Effects.Background='#152645'
if($project.Effects.PSObject.Properties.Name -contains 'PatternId'){$project.Effects.PatternId='auroraFluid';$project.Effects.Mockup='windowLight';$project.Effects.MockupTitle='Coast'}
$source=Join-Path $dir 'coast.mp4'
foreach($cut in @(@(0,5),@(5,7),@(7,11),@(11,18),@(18,24))){
    $clip=New-Object DogSC.EditorClip
    $clip.File=$source;$clip.Start=$cut[0];$clip.End=$cut[1];$project.Clips.Add($clip)
}
foreach($t in 2,7,19){$move=New-Object DogSC.EffectMove;$move.Start=$t;$move.Duration=3;$move.Zoom=1.4;$project.Effects.Moves.Add($move)}
$project.Save((Join-Path $dir 'Coast.dogscwin'))
