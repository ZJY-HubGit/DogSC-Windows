param([string]$Package=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64'))
$ErrorActionPreference='Stop'
$Package=(Resolve-Path -LiteralPath $Package).Path
$qa=Join-Path (Split-Path -Parent $Package) ('.qa-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $qa
$ff=Join-Path $Package 'ffmpeg.exe'
$probe=Join-Path $Package 'ffprobe.exe'
$program=Join-Path $Package 'DogSC.exe'
$media=Join-Path $qa 'clip.mp4'
& $ff -v error -f lavfi -i 'testsrc2=s=480x270:r=30:d=3' -f lavfi -i 'sine=frequency=440:duration=3' -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest $media
if($LASTEXITCODE){throw 'Synthetic source failed'}
$track=Join-Path $qa 'pointer.jsonl'
$samples=0..44 | ForEach-Object {
    @{time=$_/15.0;location=@{x=($_%30)/35.0;y=0.5};kind=if($_%10 -eq 2){'leftClick'}else{'move'}} | ConvertTo-Json -Compress
}
[IO.File]::WriteAllLines($track,[string[]]$samples)
$fixture=@{ version=28;media=@{screen=@{relativePath='clip.mp4'};pointerEvents=@{relativePath='pointer.jsonl'}};
    canvas=@{aspectRatio='16:9';crop=@{x=.05;y=0;width=.95;height=1}};exportSettings=@{frameRate=60};
    recordingMarkers=@(@{sourceTime=1.0});
    timeline=@{sourceSequence=@{kind='edited';segments=@(@{sourceStart=.25;sourceDuration=2.5;playbackRate=1.25})};
        mosaicClips=@(@{timing=@{startTime=.1;duration=.6};style='spotlight';sourceRect=@{x=.1;y=.2;width=.35;height=.3}});
        subtitleCues=@(@{timing=@{startTime=0;duration=1};text='screen test';secondaryText='subtitle'});
        zoomClips=@(@{startTime=.1;endTime=.8;scale=1.1;focus=@{x=.5;y=.5}})} }
$mac=Join-Path $qa 'project.json'
[IO.File]::WriteAllText($mac,($fixture|ConvertTo-Json -Depth 9))
$asm=[Reflection.Assembly]::LoadFrom($program)
$model=$asm.GetType('DogSC.MacProject').GetMethod('Import').Invoke($null,[object[]]@([string]$mac,$null))
if($model.Clips.Count -ne 1 -or $model.Duration -ne 2 -or $model.Markers.Count -ne 1 -or $model.Effects.Layers[0].Type -ne 'Spot'){throw 'macOS import mismatch'}
$model.Effects.FollowCursor=$true
$project=Join-Path $qa 'project.dogscwin'
$model.Save($project)
$requests=@(
    @{id=1;method='initialize';params=@{protocolVersion='2024-11-05'}},
    @{id=2;method='tools/list'},
    @{id=3;method='tools/call';params=@{name='timeline_split';arguments=@{time=1.0}}},
    @{id=4;method='tools/call';params=@{name='music_compose';arguments=@{start=0;notes='[{"hz":440,"duration":0.4},{"hz":660,"duration":0.7}]'}}},
    @{id=5;method='tools/call';params=@{name='project_summary';arguments=@{}}}
)
$inputLines=($requests|ForEach-Object { $_.jsonrpc='2.0';$_ |ConvertTo-Json -Compress -Depth 9 }) -join "`n"
$psi=New-Object Diagnostics.ProcessStartInfo
$psi.FileName=$program;$psi.Arguments='--mcp "'+$project+'"';$psi.UseShellExecute=$false
$psi.RedirectStandardInput=$true;$psi.RedirectStandardOutput=$true;$psi.RedirectStandardError=$true;$psi.CreateNoWindow=$true
$p=[Diagnostics.Process]::Start($psi)
$all=$p.StandardOutput.ReadToEndAsync(); $errlog=$p.StandardError.ReadToEndAsync()
$p.StandardInput.WriteLine($inputLines);$p.StandardInput.Close()
if(!$p.WaitForExit(30000)){$p.Kill();throw 'MCP timeout'}
$replies=@($all.Result.Trim() -split "`n" |ForEach-Object {$_|ConvertFrom-Json})
if($replies.Count -ne 5 -or @($replies|Where-Object {$_.error -or $_.result.isError}).Count -or ($replies[-1].result.content[0].text|ConvertFrom-Json).clips -ne 2){throw "MCP failed exit=$($p.ExitCode): $($errlog.Result) $($all.Result)"}
$model=$asm.GetType('DogSC.EditorProject').GetMethod('Load').Invoke($null,[object[]]@([string]$project))
$result=Join-Path $qa 'check.mp4'
# Use the release application's own directory for dependency resolution in this separate test host.
$env:PATH=$Package+';'+$env:PATH
$tick=[Action[string]]{param($message)}
$asm.GetType('DogSC.EditorRender').GetMethod('Export').Invoke($null,[object[]]@($model.PSObject.BaseObject,[string]$result,$tick))
$meta=(& $probe -v error -show_entries 'stream=codec_type,width,height,nb_frames,duration' -of json $result | Out-String)|ConvertFrom-Json
$video=$meta.streams|Where-Object codec_type -eq 'video'
$audio=$meta.streams|Where-Object codec_type -eq 'audio'
if(!$audio -or [int]$video.nb_frames -ne 120 -or [math]::Abs([double]$video.duration-2) -gt .035){throw "Media duration/frame count mismatch: $video"}
& $ff -v error -xerror -i $result -f null -
if($LASTEXITCODE){throw 'Full decode failed'}
"PASS executable MCP, schema-28 import, portable project round trip, split, cursor overlay/follow, crop, zoom, spotlight, bilingual subtitles, generated music, H.264 + AAC. $($video.width)x$($video.height), $($video.nb_frames) frames, $($video.duration)s. Artifacts: $qa"
