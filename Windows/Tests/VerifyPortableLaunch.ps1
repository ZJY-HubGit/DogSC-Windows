param([Parameter(Mandatory=$true)][string]$Exe,[Parameter(Mandatory=$true)][string]$Project)
$ErrorActionPreference='Stop'
$portable=(Resolve-Path -LiteralPath $Exe).Path
$fixture=(Resolve-Path -LiteralPath $Project).Path
$started=Get-Date
$bootstrap=Start-Process -FilePath $portable -ArgumentList ('"'+$fixture+'"') -WindowStyle Hidden -PassThru
$child=$null
try{
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $prefix=[IO.Path]::GetFullPath((Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'DogSC.Windows.Port\portable')).TrimEnd('\')+'\'
    while($timer.Elapsed.TotalSeconds -lt 45){
        foreach($rec in Get-CimInstance Win32_Process -Filter ("ParentProcessId="+$bootstrap.Id+" AND Name='DogSC.exe'")){
            if($rec.ExecutablePath -and $rec.ExecutablePath.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){
                $candidate=Get-Process -Id $rec.ProcessId -ErrorAction SilentlyContinue
                if($candidate -and $candidate.StartTime -ge $started.AddSeconds(-1)){$child=$candidate;break}
            }
        }
        if($child){break}
        Start-Sleep -Milliseconds 180
    }
    if(!$child){throw 'Portable launcher did not start the verified installed child'}
    $title=''
    while($timer.Elapsed.TotalSeconds -lt 65){
        $child.Refresh();$title=$child.MainWindowTitle
        if($title -like ('*'+[IO.Path]::GetFileNameWithoutExtension($fixture)+'*')){break}
        if($child.HasExited){throw 'Packaged editor exited early'}
        Start-Sleep -Milliseconds 100
    }
    if($title -notlike ('*'+[IO.Path]::GetFileNameWithoutExtension($fixture)+'*')){throw "Missing expected editor, owned title: $title"}
    "Portable GUI opened synthetic project: $title"
}finally{
    if($child -and !$child.HasExited){$child.Kill();$child.WaitForExit()}
    if($child){$child.Dispose()}
    if(!$bootstrap.HasExited){$bootstrap.Kill();$bootstrap.WaitForExit()};$bootstrap.Dispose()
}
$info=New-Object Diagnostics.ProcessStartInfo
$info.FileName=$portable;$info.Arguments='--mcp "'+$fixture+'"';$info.UseShellExecute=$false;$info.CreateNoWindow=$true
$info.RedirectStandardInput=$true;$info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
$worker=[Diagnostics.Process]::Start($info)
try{
    $worker.StandardInput.AutoFlush=$true
    foreach($rpc in 'initialize','tools/list'){
        $msg=@{id=1;jsonrpc='2.0';method=$rpc;params=@{}}
        $worker.StandardInput.WriteLine(($msg|ConvertTo-Json -Compress))
        $read=$worker.StandardOutput.ReadLineAsync()
        if(!$read.Wait(10000)){throw "Standalone EXE stdio did not flush $rpc"}
        $data=$read.Result|ConvertFrom-Json
        if($rpc -eq 'initialize' -and !$data.result.serverInfo){throw 'Invalid MCP handshake'}
        if($rpc -eq 'tools/list' -and $data.result.tools.Count -lt 20){throw 'Missing MCP tools'}
    }
    $worker.StandardInput.Close()
    if(!$worker.WaitForExit(10000) -or $worker.ExitCode){throw 'Portable MCP failed to terminate'}
    "Portable EXE answered two requests while stdin remained open; $($data.result.tools.Count) tools listed."
}finally{if(!$worker.HasExited){$worker.Kill();$worker.WaitForExit()};$worker.Dispose()}
