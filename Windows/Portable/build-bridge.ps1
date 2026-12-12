param([string]$OutputFile = (Join-Path (Split-Path -Parent $PSScriptRoot) 'DogSC.AppleBridge.exe'))
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$sources = foreach ($file in 'AppleCaptureBridge.cs','AppleCaptureNative.cs','AppleCaptureWriter.cs') {
    (Get-Item -LiteralPath (Join-Path $PSScriptRoot $file)).FullName
}
& $compiler /nologo /codepage:65001 /langversion:5 /optimize+ /platform:x64 /target:exe /main:DogSC.AppleBridge /r:System.Core.dll /r:System.Web.Extensions.dll "/out:$OutputFile" $sources
if ($LASTEXITCODE) { throw "USB bridge compilation failed ($LASTEXITCODE)." }
