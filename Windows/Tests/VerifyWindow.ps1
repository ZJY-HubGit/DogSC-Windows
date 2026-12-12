param([Parameter(Mandatory=$true)][string]$Project,[Parameter(Mandatory=$true)][string]$Exe)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class DogSCTestWindows {
    delegate bool Visitor(IntPtr h,IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor f,IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent,Visitor f,IntPtr state);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder s,int size);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int size);
    public static Dictionary<IntPtr,string> ForProcess(int pid) {
        var result=new Dictionary<IntPtr,string>();
        EnumWindows(delegate(IntPtr h,IntPtr state){uint p;GetWindowThreadProcessId(h,out p);
            if(p==pid){var s=new StringBuilder(240);GetWindowText(h,s,s.Capacity);if(s.Length>0)result[h]=s.ToString();}
            return true;},IntPtr.Zero);return result;
    }
    public static int Buttons(IntPtr window) {
        int n=0;EnumChildWindows(window,delegate(IntPtr h,IntPtr state){var s=new StringBuilder(128);GetClassName(h,s,128);
            if(s.ToString().IndexOf("BUTTON",StringComparison.OrdinalIgnoreCase)>=0)n++;return true;},IntPtr.Zero);return n;
    }
}
'@
$exePath=(Resolve-Path -LiteralPath $Exe).Path
$projectPath=(Resolve-Path -LiteralPath $Project).Path
function WindowOf($worker,[string]$needle) {
    $scope=[Windows.Automation.TreeScope]::Children
    $root=[Windows.Automation.AutomationElement]::RootElement
    $pidMatch=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty),$worker.Id
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        if($worker.HasExited){throw "Process exited $($worker.ExitCode)"}
        foreach($entry in [DogSCTestWindows]::ForProcess($worker.Id).GetEnumerator()){
            if($entry.Value -like $needle){return [Windows.Automation.AutomationElement]::FromHandle($entry.Key)}
        }
        Start-Sleep -Milliseconds 200
    } while ($timer.Elapsed.TotalSeconds -lt 20)
    throw "Window missing: $needle. Owned windows: $([DogSCTestWindows]::ForProcess($worker.Id).Values -join ', ')"
}
function CloseTest($worker){
    if($worker -and !$worker.HasExited){$worker.Kill();$worker.WaitForExit()}
    if($worker){$worker.Dispose()}
}
function Query([string]$name,$arguments){
    $info=New-Object Diagnostics.ProcessStartInfo
    $info.FileName=$exePath;$info.Arguments='--mcp "'+$projectPath+'"';$info.UseShellExecute=$false
    $info.CreateNoWindow=$true;$info.RedirectStandardInput=$true;$info.RedirectStandardOutput=$true
    $client=[Diagnostics.Process]::Start($info)
    try {
        $out=$client.StandardOutput.ReadToEndAsync()
        $msg=@{id=1;jsonrpc='2.0';method='tools/call';params=@{name=$name;arguments=$arguments}}
        $client.StandardInput.WriteLine(($msg|ConvertTo-Json -Compress -Depth 8));$client.StandardInput.Close()
        if(!$client.WaitForExit(12000)){throw 'Live MCP timeout'}
        $reply=$out.Result|ConvertFrom-Json
        if($reply.result.isError){throw $reply.result.content[0].text}
        return ($reply.result.content[0].text|ConvertFrom-Json)
    } finally { CloseTest $client }
}
try{
    $homeTestProcess=Start-Process -FilePath $exePath -PassThru -WindowStyle Hidden
    $w=WindowOf $homeTestProcess 'DogSC*'
    $null=$homeTestProcess.WaitForInputIdle(5000)
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $isRecord=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty),([Windows.Automation.ControlType]::Button)
    do{$buttons=$w.FindAll([Windows.Automation.TreeScope]::Descendants,$isRecord).Count;if($buttons -ge 4){break};Start-Sleep -Milliseconds 150}while($timer.Elapsed.TotalSeconds -lt 3)
    $bar=$w.Current.BoundingRectangle
    if($buttons -lt 4 -or $bar.Width -lt $bar.Height*4){throw "Recording island mismatch: '$($w.Current.Name)', $buttons buttons, $bar"}
    "Recorder started: $($w.Current.Name), $buttons buttons, $bar"
} finally {CloseTest $homeTestProcess}
try{
    $editor=Start-Process -FilePath $exePath -ArgumentList ('"'+$projectPath+'"') -PassThru -WindowStyle Hidden
    $w=WindowOf $editor '*project*'
    "Editor started: $($w.Current.Name)"
    $before=(Get-FileHash -LiteralPath $projectPath).Hash
    $original=Query 'project_summary' @{}
    $null=Query 'timeline_split' @{time=.32}
    $after=Query 'project_summary' @{}
    if($after.clips -ne $original.clips+1 -or (Get-FileHash -LiteralPath $projectPath).Hash -ne $before){throw 'Live session edits did not stay in the editor'}
    "Live MCP: $($original.clips) -> $($after.clips) clips, disk project untouched"
} finally {CloseTest $editor}
