param([string]$Package=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64'),[switch]$Mandarin)
$ErrorActionPreference='Stop'
$packageDir=(Resolve-Path -LiteralPath $Package).Path
$program=Join-Path $packageDir 'DogSC.exe'
$ff=Join-Path $packageDir 'ffmpeg.exe'
$root=Split-Path -Parent $packageDir
$name='.speech-mcp-test-'+[guid]::NewGuid().ToString('N')
$dir=Join-Path $root $name
$null=New-Item -ItemType Directory -Path $dir
$p=$null
function Request([string]$Tool,[hashtable]$Arguments=@{},[switch]$ExpectError){
    $msg=@{id=1;jsonrpc='2.0';method='tools/call';params=@{name=$Tool;arguments=$Arguments}}|ConvertTo-Json -Compress -Depth 12
    $p.StandardInput.WriteLine($msg)
    $line=$p.StandardOutput.ReadLineAsync()
    if(!$line.Wait(120000)){throw ('MCP timeout '+$Tool)}
    $reply=$line.Result | ConvertFrom-Json
    if($ExpectError){if(!$reply.result.isError){throw "Expected $Tool to reject request"};return}
    if($reply.error -or $reply.result.isError){throw ("$Tool failed "+$line.Result)}
    return ($reply.result.content[0].text | ConvertFrom-Json)
}
try{
    if($Mandarin){
        $locale='zh-CN';$language='zh';$catalog=New-Object -ComObject SAPI.SpObjectTokenCategory
        $catalog.SetId('HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices',$false)
        $token=@($catalog.EnumerateTokens('Language=804',''))[0]
        $speech=New-Object -ComObject SAPI.SpVoice
        $speech.Voice=$token  # A null token selects the Windows default, which can route Chinese text to OneCore.
        $stream=New-Object -ComObject SAPI.SpFileStream
        $stream.Open((Join-Path $dir 'speech.wav'),3,$false)
        try{
            $speech.AudioOutputStream=$stream
            $prompt=-join (@(27426,36814,20351,29992,23631,24149,24405,21046,36719,20214,12290,36825,26159,19968,27573,23383,24149,27979,35797,12290)|ForEach-Object {[char]$_})
            $null=$speech.Speak($prompt,0)
        }finally{$stream.Close()}
    }else{
      $locale='en-US';$language='en';Add-Type -AssemblyName System.Speech
      $synth=New-Object System.Speech.Synthesis.SpeechSynthesizer
      try{
        $voice=$synth.GetInstalledVoices()|Where-Object {$_.Enabled -and $_.VoiceInfo.Culture.TwoLetterISOLanguageName -eq 'en'}|Select-Object -First 1
        if(!$voice){throw 'This test requires an installed English SAPI voice'}
        $synth.SelectVoice($voice.VoiceInfo.Name)
        $synth.SetOutputToWaveFile((Join-Path $dir 'speech.wav'))
        $synth.Speak('Welcome to the recording studio. This is a test of captions.')
      }finally{$synth.Dispose()}
    }
    $clip=Join-Path $dir 'speech.mp4';$project=Join-Path $dir 'speech.dogscwin'
    & $ff -v error -f lavfi -i 'color=s=160x90:r=30:d=8' -i (Join-Path $dir 'speech.wav') -af 'adelay=900,apad' -t 8 -pix_fmt yuv420p -c:v libx264 -c:a aac $clip
    if($LASTEXITCODE){throw 'Failed to generate synthetic movie'}
    $null=[Reflection.Assembly]::LoadFrom($program);$model=New-Object DogSC.EditorProject;$source=New-Object DogSC.EditorClip
    $source.File=$clip;$source.End=8;$model.Clips.Add($source);$model.Save($project)
    $pi=New-Object Diagnostics.ProcessStartInfo
    $pi.FileName=$program;$pi.Arguments='--mcp "'+$project+'"';$pi.UseShellExecute=$false;$pi.CreateNoWindow=$true
    $pi.RedirectStandardInput=$true;$pi.RedirectStandardOutput=$true;$pi.RedirectStandardError=$true
    $pi.EnvironmentVariables['TEMP']=$dir;$pi.EnvironmentVariables['TMP']=$dir
    $p=[Diagnostics.Process]::Start($pi);$p.StandardInput.AutoFlush=$true
    $asr=Request audio_transcribe @{language=$locale}
    if($asr.words.Count -lt 5 -or $asr.words[-1].e -le $asr.words[0].s -or !$asr.analysisId){throw 'Missing recognized words or timestamps'}
    if(!$Mandarin -and ($asr.phrases.text -join ' ') -notmatch '(?i)studio|recording'){throw 'Synthesized English transcript is missing'}
    if($Mandarin -and (($asr.words.t -join '') -notmatch '[\u4e00-\u9fff]' -or ($asr.words.t -join '').Contains([char]0xfffd))){throw 'Chinese token text is missing or invalid'}
    $edit=Request audio_analyze_edits @{language=$language;includeWords=$true;includeWaveform=$true}
    if(!$edit.pauses.Count -or !$edit.waveform.Count -or $edit.analysisId -ne $asr.analysisId -or $edit.measurementStep -ne .01){throw 'Missing independent waveform/quiet interval evidence'}
    $mid=[int][math]::Floor($asr.words.Count/2);$last=$asr.words.Count-1
    $subs=Request subtitles_set_from_words @{analysisId=$asr.analysisId;cues=@(@{from=0;to=$mid-1;holdToNext=$true},@{from=$mid;to=$last})}
    if($subs.count -ne 2 -or [math]::Abs($subs.cueTimes[0].end-$subs.cueTimes[1].start) -gt .001){throw 'Word ranges or holdToNext failed'}
    $a=Request subtitles_get @{format='cues'}
    $correct=Request subtitles_update_text @{cues=@(@{id=$a.cues[0].id;text='Corrected caption';secondary='Alternate wording'})}
    if($correct.cues[0].start -ne $a.cues[0].start -or $correct.cues[0].end -ne $a.cues[0].end -or $correct.cues[1].text -ne $a.cues[1].text){throw 'Correction changed caption timing/neighbor'}
    Request -Tool subtitles_update_text -Arguments @{cues=@(@{id='999';text='invalid'})} -ExpectError
    $null=Request subtitles_set @{cues=@(@{start=0;end=8;text='Wide cue'})}
    $aligned=Request subtitles_align_to_speech
    if($aligned.cues[0].start -lt .3 -or $aligned.cues[0].end -gt 7.3 -or $aligned.cues[0].text -ne 'Wide cue'){throw 'Speech edge alignment failed'}
    Request -Tool audio_transcribe -Arguments @{language='_%!'} -ExpectError
    Request -Tool subtitles_set_from_words -Arguments @{analysisId=$asr.analysisId;cues=@(@{from=0;to=$last+50})} -ExpectError
    $null=Request timeline_set_clip @{index=0;volume=.5}
    Request -Tool subtitles_set_from_words -Arguments @{analysisId=$asr.analysisId;cues=@(@{from=0;to=1})} -ExpectError
    $saved=[DogSC.EditorProject]::Load($project)
    if($saved.Effects.SubtitleText -notmatch 'Wide cue' -or $saved.Clips[0].Volume -ne .5){throw 'Saved project failed late/stale correction persistence check'}
    "PASS offline Whisper: $($asr.words.Count) timed words, $($edit.pauses.Count) measured pauses, $($edit.waveform.Count) waveform bins. Aligned [0,8] to [$($aligned.cues[0].start),$($aligned.cues[0].end)]. Word ranges, text correction, stale/invalid input handling and SRT persistence verified."
}finally{
    if($p){if(!$p.HasExited){$p.StandardInput.Close();if(!$p.WaitForExit(3000)){$p.Kill();$p.WaitForExit()}};$p.Dispose()}
    $target=[IO.Path]::GetFullPath($dir)
    if([IO.Path]::GetDirectoryName($target) -eq $root -and [IO.Path]::GetFileName($target) -eq $name -and [IO.Directory]::Exists($target)){Remove-Item -LiteralPath $target -Recurse -Force}
}
