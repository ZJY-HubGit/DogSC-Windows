param([string]$Before,[string]$After=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64/DogSC.exe'),[string]$Screenshots)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$name='.record-toolbar-'+[Guid]::NewGuid().ToString('N');$dir=Join-Path $root $name
$null=New-Item -ItemType Directory -Path $dir
try{
    $fw=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $test=Join-Path $dir 'VerifyCaptureToolbar.exe'
    $manifest=Join-Path (Split-Path -Parent $PSScriptRoot) 'app.manifest'
    & "$fw\csc.exe" /nologo /codepage:65001 /langversion:5 /target:exe /platform:x64 "/win32manifest:$manifest" "/out:$test" /r:System.Windows.Forms.dll /r:System.Drawing.dll (Join-Path $PSScriptRoot 'VerifyCaptureToolbar.cs')
    if($LASTEXITCODE){throw 'Capture toolbar harness build failed'}
    $runs=@(@('after',$After),@('after96',$After))
    if($Before){$runs=@(,@('before',$Before))+$runs}
    foreach($row in $runs){
        $prefs=Join-Path $dir $row[0];$null=New-Item -ItemType Directory -Path $prefs
        $argv=@((Resolve-Path -LiteralPath $row[1]).Path,$prefs,$row[0])
        if($Screenshots){$argv+=Join-Path ([IO.Path]::GetFullPath($Screenshots)) $row[0]}
        & $test @argv
        if($LASTEXITCODE){throw "Capture toolbar comparison failed ($($row[0]))"}
    }
}finally{
    $path=[IO.Path]::GetFullPath($dir)
    if([IO.Path]::GetDirectoryName($path) -eq $root -and [IO.Path]::GetFileName($path) -eq $name -and [IO.Directory]::Exists($path)){Remove-Item -LiteralPath $path -Recurse -Force}
}
