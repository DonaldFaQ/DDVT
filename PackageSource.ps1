param(
    [string]$OutputDirectory = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$sourceRoot = (Resolve-Path -LiteralPath $PSScriptRoot).Path
$outputRoot = [System.IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-Path -LiteralPath $outputRoot -PathType Container)) {
    New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null
}

$stamp = Get-Date -Format 'yyyy.MM.dd_HH.mm'
$archivePath = Join-Path $outputRoot "DDVT-Toolset_Source_$stamp.zip"
$stagePath = Join-Path ([System.IO.Path]::GetTempPath()) ('DDVT-Toolset-Source-' + [guid]::NewGuid().ToString('N'))
$packageRoot = Join-Path $stagePath 'DDVT-Toolset'
$includeDirectories = @('Assets', 'Source', 'Documentation', 'languages', 'Themes', 'designs')

try {
    New-Item -ItemType Directory -Path $packageRoot -Force | Out-Null
    foreach ($directoryName in $includeDirectories) {
        $sourceDirectory = Join-Path $sourceRoot $directoryName
        if (Test-Path -LiteralPath $sourceDirectory -PathType Container) {
            Copy-Item -LiteralPath $sourceDirectory -Destination $packageRoot -Recurse
        }
    }
    Get-ChildItem -LiteralPath $sourceRoot -File -Force | Where-Object { $_.Extension -in '.cs','.xaml','.csproj','.ps1','.cmd','.ico','.manifest' -or $_.Name -in 'README.md','CHANGELOG.md','DOWNLOAD.md','.gitignore' } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $packageRoot }

    $toolFolder = Join-Path $packageRoot 'tools'
    New-Item -ItemType Directory -Force -Path $toolFolder | Out-Null
    Copy-Item -LiteralPath (Join-Path $sourceRoot 'tools/changelog.txt') -Destination $toolFolder
    Copy-Item -LiteralPath (Join-Path $sourceRoot 'tools/MediaInfo.dll') -Destination $toolFolder
    Compress-Archive -Path $packageRoot -DestinationPath $archivePath -CompressionLevel Optimal -Force
    $archive = [System.IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        $entries = $archive.Entries
        # Windows PowerShell and PowerShell 7 can use different ZIP path separators.
        $files = @{}
        foreach ($entry in $entries) {
            $files[$entry.FullName.Replace('\', '/')] = $entry.Length
        }
        foreach ($required in 'Build.ps1', 'DDVT-Toolset.csproj', 'DDVT.ico', 'MediaInfo.ico', 'EmbedShellIcons.ps1', 'languages/de.localized_text', 'languages/de.png', 'tools/MediaInfo.dll') {
            if (-not $files["DDVT-Toolset/$required"]) {
                throw "Missing or empty file in source archive: $required"
            }
        }
        if ($entries | Where-Object { $_.FullName -match '\.exe$' }) {
            throw 'The source archive unexpectedly contains a compiled executable.'
        }
    }
    finally { $archive.Dispose() }

    Write-Output "Source archive created: $archivePath"
}
finally {
    if (Test-Path -LiteralPath $stagePath) {
        $resolvedStage = (Resolve-Path -LiteralPath $stagePath).Path
        $tempRoot = [System.IO.Path]::GetTempPath()
        if (-not $resolvedStage.StartsWith($tempRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Refusing to remove a staging path outside the temp directory: $resolvedStage"
        }
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}
