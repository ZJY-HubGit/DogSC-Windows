param([Parameter(Mandatory=$true)][string]$Project,[Parameter(Mandatory=$true)][string]$Exe,[Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$folder=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
$framework=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$references=foreach($lib in 'System','System.Core','System.Drawing','System.Windows.Forms','System.Xaml','WPF/WindowsBase','WPF/PresentationCore','WPF/PresentationFramework'){
    '/r:'+(Join-Path $framework ($lib+'.dll'))
}
$program=Join-Path $folder 'VerifySheets.exe'
$manifest=Join-Path (Split-Path -Parent $PSScriptRoot) 'app.manifest'
& (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /platform:x64 /target:exe "/win32manifest:$manifest" "/out:$program" $references (Join-Path $PSScriptRoot 'VerifySheets.cs')
if($LASTEXITCODE){throw 'Compilation failed'}
$testName='export-'+[guid]::NewGuid().ToString('N')
$info=New-Object Diagnostics.ProcessStartInfo
$info.FileName=$program
$info.Arguments=('"'+(Resolve-Path -LiteralPath $Exe).Path+'" "'+(Resolve-Path -LiteralPath $Project).Path+'" "'+$folder+'" '+$testName)
$info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.RedirectStandardError=$true;$info.RedirectStandardOutput=$true
$worker=[Diagnostics.Process]::Start($info)
try{
    $out=$worker.StandardOutput.ReadToEndAsync();$err=$worker.StandardError.ReadToEndAsync()
    if(!$worker.WaitForExit(125000)){$worker.Kill();throw 'UI verification timed out'}
    if($worker.ExitCode){throw $err.Result}
    $out.Result
}finally{$worker.Dispose()}
