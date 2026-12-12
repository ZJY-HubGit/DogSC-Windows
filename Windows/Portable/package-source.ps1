# Assemble the GitHub source tree from explicit inputs, including hidden Git metadata files.
param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$target=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
$zip=$target+'.zip'
if([IO.Directory]::Exists($target) -or [IO.File]::Exists($target) -or [IO.File]::Exists($zip)){
    throw 'Choose a new destination directory. The source tree and ZIP must not already exist.'
}
function Add-SourceFile([string]$relative){
    $dest=Join-Path $target $relative
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
    [IO.File]::Copy((Join-Path $root $relative),$dest)
}
foreach($relative in @(
    '.gitignore','.gitattributes','README.md','LICENSE','docs/dependencies.md','docs/images/editor.jpg','docs/images/recording.png',
    'upstream/LICENSE','upstream/Resources/en.lproj/Localizable.strings','upstream/Resources/AppIconMaster.png',
    'upstream/Sources/DogSCApp/AppLineIcon.swift','upstream/Resources/Fonts/LICENSE.txt','upstream/Resources/Fonts/README.md','upstream/Resources/Fonts/SHA256SUMS',
    'Windows/app.manifest','Windows/DogSC.ico','Windows/MacIcons.tsv','Windows/THIRD-PARTY.txt','Windows/zh-guide.txt','Windows/ai-help-zh.txt','Windows/build.ps1',
    'Windows/Tests/Fixtures/grace_hopper.jpg','Windows/MotionRuntime/rive.wasm','Windows/MotionRuntime/canvas_advanced.mjs',
    'Windows/MotionRuntime/design.html','Windows/MotionRuntime/LICENSE','Windows/MotionRuntime/package.json',
    'Windows/IosRuntime/LICENSE','Windows/IosRuntime/DRIVER_DEPENDENCIES.md','Windows/IosRuntime/THIRD_PARTY_NOTICES.md',
    'Windows/WhisperRuntime/SOURCES.txt','Windows/WhisperRuntime/LICENSE-model.txt','Windows/WhisperRuntime/LICENSE-whisper.cpp.txt'
)){Add-SourceFile $relative}
$groups=@{
    'Windows'=@('*.cs')
    'Windows/AppleCaptureHelper'=@('*.cs')
    'Windows/Tests'=@('*.cs','*.ps1')
    'Windows/Tools'=@('*.ps1','*.cjs')
    'Windows/Portable'=@('*.cs','*.ps1','*.cmd','*.txt')
    'Windows/IosRuntime/licenses'=@('*.txt','*.md')
}
foreach($dir in $groups.Keys){
    foreach($pattern in $groups[$dir]){
        foreach($inputFile in Get-ChildItem -LiteralPath (Join-Path $root $dir) -File -Filter $pattern){
            Add-SourceFile (Join-Path $dir $inputFile.Name)
        }
    }
}
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
try {
    $parent=[IO.Path]::GetDirectoryName($target)
    foreach($file in Get-ChildItem -LiteralPath $target -File -Recurse -Force){
        $entry=$file.FullName.Substring($parent.Length+1).Replace('\','/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$entry,[IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $archive.Dispose() }
Get-Item -LiteralPath $target,$zip | Select-Object FullName
