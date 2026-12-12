param([string]$App=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64/DogSC.exe'),[switch]$ProbeInstalled,[switch]$SimulateLogin)
$ErrorActionPreference='Stop'
$appPath=(Resolve-Path -LiteralPath $App).Path
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$name='.codex-cli-test-'+[guid]::NewGuid().ToString('N')
$dir=Join-Path $root $name;$null=New-Item -ItemType Directory -Path $dir
try{
    $fw=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $exe=Join-Path $dir 'VerifyCodexCli.exe'
    & "$fw\csc.exe" /nologo /codepage:65001 /langversion:5 /target:exe /platform:x64 "/out:$exe" (Join-Path $PSScriptRoot 'VerifyCodexCli.cs')
    if($LASTEXITCODE){throw 'Codex CLI harness compilation failed'}
    $options=@($appPath);if($ProbeInstalled){$options+='--installed'};if($SimulateLogin){$options+='--simulate-login'}
    & $exe @options
    if($LASTEXITCODE){throw 'Codex CLI tests failed'}
}finally{
    $full=[IO.Path]::GetFullPath($dir)
    if([IO.Path]::GetDirectoryName($full) -eq $root -and [IO.Path]::GetFileName($full) -eq $name -and [IO.Directory]::Exists($full)){Remove-Item -LiteralPath $full -Recurse -Force}
}
