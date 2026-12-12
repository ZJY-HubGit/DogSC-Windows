param([string]$App=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64/DogSC.exe'),[string]$Screenshot)
$ErrorActionPreference='Stop'
$program=(Resolve-Path -LiteralPath $App).Path
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$name='.settings-window-'+[Guid]::NewGuid().ToString('N');$dir=Join-Path $root $name
$null=New-Item -ItemType Directory -Path $dir
try{
    $fw=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $libs=foreach($lib in 'System','System.Core','System.Xaml','System.Windows.Forms','System.Drawing','WPF/WindowsBase','WPF/PresentationCore','WPF/PresentationFramework'){
        '/r:'+(Join-Path $fw ($lib+'.dll'))
    }
    $test=Join-Path $dir 'VerifySettingsWindow.exe'
    $manifest=Join-Path (Split-Path -Parent $PSScriptRoot) 'app.manifest'
    & "$fw\csc.exe" /nologo /codepage:65001 /langversion:5 /target:exe /platform:x64 "/win32manifest:$manifest" "/out:$test" $libs (Join-Path $PSScriptRoot 'VerifySettingsWindow.cs')
    if($LASTEXITCODE){throw 'Settings test build failed'}
    $arguments=@($program,$dir)
    if($Screenshot){$arguments+=[IO.Path]::GetFullPath($Screenshot)}
    & $test @arguments
    if($LASTEXITCODE){throw "Settings test failed ($LASTEXITCODE)"}
}finally{
    $path=[IO.Path]::GetFullPath($dir)
    if([IO.Path]::GetDirectoryName($path) -eq $root -and [IO.Path]::GetFileName($path) -eq $name -and [IO.Directory]::Exists($path)){Remove-Item -LiteralPath $path -Recurse -Force}
}
