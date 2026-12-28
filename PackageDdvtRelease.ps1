param([Parameter(Mandatory=$true)][string]$Dist, [Parameter(Mandatory=$true)][string]$Output)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = [IO.Path]::GetFullPath($Dist).TrimEnd('\')
$outputPath = [IO.Path]::GetFullPath($Output)
if (-not [IO.File]::Exists((Join-Path $root 'DDVT-Toolset.exe'))) { throw 'Release executable missing.' }
if (-not [IO.Directory]::Exists((Join-Path $root 'languages'))) { throw 'Language files missing.' }
$temporary = $outputPath + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
try {
    $stream = [IO.File]::Create($temporary)
    try {
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            $files = @((Get-Item -LiteralPath (Join-Path $root 'DDVT-Toolset.exe')))
            foreach ($name in @('README.md','README.txt','DOWNLOAD.md')) {
                $path = Join-Path $root $name
                if ([IO.File]::Exists($path)) { $files += Get-Item -LiteralPath $path }
            }
            foreach ($folder in @('languages','tools','designs')) {
                $path = Join-Path $root $folder
                if ([IO.Directory]::Exists($path)) { $files += @(Get-ChildItem -LiteralPath $path -Recurse -File) }
            }
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($root.Length + 1).Replace('\','/')
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $relative,
                    [IO.Compression.CompressionLevel]::Fastest) | Out-Null
            }
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
    if ([IO.File]::Exists($outputPath)) { [IO.File]::Delete($outputPath) }
    [IO.File]::Move($temporary, $outputPath)
    Write-Output "Release container: $outputPath"
} finally { if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) } }
