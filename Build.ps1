param([switch]$SkipArchive)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
function Get-DdvtSha256([string]$Path) {
    $stream = [IO.File]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)) }
    finally { $sha.Dispose(); $stream.Dispose() }
}
$target = Join-Path $PSScriptRoot 'dist/DDVT-Toolset.exe'
$stage = Join-Path $PSScriptRoot ('obj/publish-' + [guid]::NewGuid().ToString('N'))
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
foreach ($name in 'de.localized_text','de.png') {
    if (!(Test-Path -LiteralPath "languages/$name")) { throw "Missing language file $name" }
}
if (!(Test-Path -LiteralPath 'README.md')) { throw 'README.md missing' }
try {
dotnet publish DDVT-Toolset.csproj -c Release -r win-x64 --self-contained true -o $stage /p:PublishSingleFile=true /p:IncludeAllContentForSelfExtract=true /p:EnableCompressionInSingleFile=true /p:DebugType=None /p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
if (!(Test-Path -LiteralPath "$stage/DDVT-Toolset.exe")) { throw 'Executable missing' }
# Sign the published executable with the local, non-exportable DDVT certificate.
Import-Module Microsoft.PowerShell.Security -ErrorAction Stop
# No certificate is installed into Trusted Root or Trusted Publishers.
$signingCert = Get-ChildItem Cert:\CurrentUser\My |
    Where-Object { $_.Subject -eq 'CN=DonaldFaQ / TeamQfG' -and $_.HasPrivateKey -and
        $_.NotBefore -le (Get-Date) -and $_.NotAfter -gt (Get-Date).AddDays(1) } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if (!$signingCert) {
    $signingCert = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=DonaldFaQ / TeamQfG' -CertStoreLocation 'Cert:\CurrentUser\My' -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(3)
}
$publishedExe = Join-Path $stage 'DDVT-Toolset.exe'
$null = Set-AuthenticodeSignature -LiteralPath $publishedExe -Certificate $signingCert -HashAlgorithm SHA256
$signature = Get-AuthenticodeSignature -LiteralPath $publishedExe
if (!$signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne $signingCert.Thumbprint -or
    $signature.Status -in @('NotSigned','HashMismatch','NotSupportedFileFormat','Incompatible')) {
    throw "Executable signing failed: $($signature.Status) $($signature.StatusMessage)"
}
Write-Host "DDVT signed locally: $($signingCert.Thumbprint) ($($signature.Status))"
Get-Process DDVT-Toolset -ErrorAction SilentlyContinue | Where-Object Path -eq $target | ForEach-Object {
    [void]$_.CloseMainWindow()
    if (!$_.WaitForExit(5000)) { $_.Kill(); $_.WaitForExit() }
}
New-Item -ItemType Directory -Force -Path 'dist','dist/languages' | Out-Null
New-Item -ItemType Directory -Force -Path 'dist/tools' | Out-Null
Copy-Item -LiteralPath 'tools/changelog.txt' -Destination 'dist/tools/changelog.txt' -Force
Copy-Item -LiteralPath 'README.md' -Destination 'dist/README.md' -Force
if ((Get-DdvtSha256 'README.md') -ne (Get-DdvtSha256 'dist/README.md')) { throw 'README copy verification failed' }
& "$PSScriptRoot/GenerateReadmeText.ps1" -SourceRoot $PSScriptRoot -Destination (Join-Path $PSScriptRoot 'dist/README.txt')
& "$PSScriptRoot/GenerateDownloadPage.ps1" -SourceRoot $PSScriptRoot -Destination (Join-Path $PSScriptRoot 'dist/DOWNLOAD.md')
Copy-Item -LiteralPath "$stage/DDVT-Toolset.exe" -Destination $target -Force
foreach ($name in 'de.localized_text','de.png') {
    Copy-Item -LiteralPath "languages/$name" -Destination "dist/languages/$name" -Force
    if ((Get-DdvtSha256 "languages/$name") -ne (Get-DdvtSha256 "dist/languages/$name")) { throw 'Language verification failed' }
}
# Portable RAW indexing dependencies.
[IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'dist/tools/AviSynth')) | Out-Null
foreach ($relative in @('MediaInfo.dll','AviSynth.dll','AviSynth.dll.version','AviSynth/LSMASHSource.dll','AviSynth/LSMASHSource.dll.version','AviSynth/LSMASH-Works-LICENSE.txt',
    'AviSynth/AviSynth-GPL.txt','AviSynth/AviSynth-LGPL.txt','AviSynth/README.txt')) {
    $from = Join-Path $PSScriptRoot "tools/$relative"
    $to = Join-Path $PSScriptRoot "dist/tools/$relative"
    if (!(Test-Path -LiteralPath $to) -or (Get-DdvtSha256 $from) -ne (Get-DdvtSha256 $to)) {
        Copy-Item -LiteralPath $from -Destination $to -Force
    }
    if ((Get-DdvtSha256 $from) -ne (Get-DdvtSha256 $to)) { throw "AviSynth copy failed: $relative" }
}
if (!(Test-Path -LiteralPath 'designs')) { throw 'Design folder missing' }
New-Item -ItemType Directory -Force -Path 'dist/designs' | Out-Null
Get-ChildItem -LiteralPath 'designs' -File | Where-Object { $_.Extension -in '.json','.svg' } | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination 'dist/designs' -Force
    if ((Get-DdvtSha256 $_.FullName) -ne (Get-DdvtSha256 (Join-Path 'dist/designs' $_.Name))) { throw 'Design copy verification failed' }
}
$referenceRoot = Join-Path $PSScriptRoot 'designs/Reference'
if (Test-Path -LiteralPath $referenceRoot) {
    foreach ($file in Get-ChildItem -LiteralPath $referenceRoot -Recurse -File) {
        $relative = $file.FullName.Substring($referenceRoot.Length + 1)
        $destination = Join-Path (Join-Path $PSScriptRoot 'dist/designs/Reference') $relative
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
        if ((Get-DdvtSha256 $file.FullName) -ne (Get-DdvtSha256 $destination)) { throw 'Design reference copy failed' }
    }
}
Get-Item -LiteralPath $target
$fileVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($target)
$version = "{0}.{1}.{2}" -f $fileVersion.FileMajorPart, $fileVersion.FileMinorPart, $fileVersion.FileBuildPart
& "$PSScriptRoot/PackageDdvtRelease.ps1" -Dist "$PSScriptRoot/dist" -Output (Join-Path (Split-Path $PSScriptRoot -Parent) "DDVT-Toolset-$version-win-x64.zip")
if (!$SkipArchive) { & "$PSScriptRoot/PackageSource.ps1" -OutputDirectory (Split-Path $PSScriptRoot -Parent) }
} finally {
    $stagePath = [IO.Path]::GetFullPath($stage)
    $objPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'obj'))
    if ([IO.Path]::GetDirectoryName($stagePath) -eq $objPath -and
        [IO.Path]::GetFileName($stagePath) -match '^publish-[0-9a-f]{32}$' -and
        (Test-Path -LiteralPath $stagePath)) {
        Remove-Item -LiteralPath $stagePath -Recurse -Force
    }
}
