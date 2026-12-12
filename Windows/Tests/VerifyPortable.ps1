param(
    [string]$Package=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-Windows-x64'),
    [string]$Executable=(Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'DogSC-v0.2.1-Windows-x64.exe'),
    [string]$TemporaryParent,
    [switch]$ExerciseApplication
)
$ErrorActionPreference='Stop'
$Package=(Resolve-Path -LiteralPath $Package).Path
$Executable=(Resolve-Path -LiteralPath $Executable).Path
function Get-FileManifest([string]$Directory) {
    $manifest=New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::Ordinal)
    $base=[IO.Path]::GetFullPath($Directory).TrimEnd('\')+'\'
    foreach($item in Get-ChildItem -LiteralPath $base -Recurse -Force -File) {
        $key=$item.FullName.Substring($base.Length)
        $manifest.Add($key,(Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash)
    }
    return ,$manifest
}
# Desktop CLR LoadFrom interprets a "#" in a URI-based temp path as a fragment.
# Use a sibling of the known-working folder release, or a caller-selected writeable directory.
if(!$TemporaryParent){$TemporaryParent=Split-Path -Parent $Package}
$parent=(Resolve-Path -LiteralPath $TemporaryParent).Path.TrimEnd('\')
$name='DogSC-portable-check-'+[Guid]::NewGuid().ToString('N')
$testRoot=Join-Path $parent $name
# Create a new private working directory and only remove that exact directory.
$null=New-Item -ItemType Directory -Path $testRoot
try {
    $expanded=Join-Path $testRoot 'portable test'
    $launch=New-Object Diagnostics.ProcessStartInfo
    $launch.FileName=$Executable
    $launch.Arguments='--extract-to "'+$expanded+'"'
    $launch.UseShellExecute=$false
    $launch.CreateNoWindow=$true
    $process=[Diagnostics.Process]::Start($launch)
    try {
        if(!$process.WaitForExit(240000)){
            $process.Kill();$process.WaitForExit()
            throw 'Portable extraction timed out.'
        }
        if($process.ExitCode -ne 0){throw "Portable extraction failed, exit code $($process.ExitCode)."}
    } finally {$process.Dispose()}
    $expected=Get-FileManifest $Package
    $actual=Get-FileManifest $expanded
    if(!$expected.ContainsKey('DogSC.exe')){throw 'Reference directory contains no DogSC.exe.'}
    foreach($key in $expected.Keys){
        if(!$actual.ContainsKey($key)){throw "Portable payload omitted $key"}
        if($expected[$key] -ne $actual[$key]){throw "SHA-256 mismatch for $key"}
    }
    foreach($key in $actual.Keys){if(!$expected.ContainsKey($key)){throw "Unexpected portable payload file $key"}}
    if($ExerciseApplication){
        # Keep loaded verification assemblies in a child process, freeing files before cleanup.
        $ps=Join-Path $env:WINDIR 'System32/WindowsPowerShell/v1.0/powershell.exe'
        & $ps -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'VerifyPackage.ps1') -Package $expanded
        if($LASTEXITCODE -ne 0){throw "Extracted application smoke test failed ($LASTEXITCODE)."}
    }
    "PASS all $($actual.Count) relative paths and SHA-256 digests match. Launcher SHA-256: $((Get-FileHash -LiteralPath $Executable -Algorithm SHA256).Hash)."
} finally {
    $resolved=(Resolve-Path -LiteralPath $testRoot).Path
    if([IO.Path]::GetDirectoryName($resolved) -ne $parent -or [IO.Path]::GetFileName($resolved) -ne $name){
        throw "Unexpected verification directory, leaving it intact: $resolved"
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}

