param(
    [string]$SourceRoot = $PSScriptRoot,
    [string]$Destination = (Join-Path $PSScriptRoot 'dist/DOWNLOAD.md'),
    [switch]$UpdateSource
)

$ErrorActionPreference = 'Stop'
$templatePath = Join-Path $SourceRoot 'DOWNLOAD.md'
$page = [IO.File]::ReadAllText($templatePath)
$changelog = [IO.File]::ReadAllText((Join-Path $SourceRoot 'CHANGELOG.md')).Trim()
[xml]$project = [IO.File]::ReadAllText((Join-Path $SourceRoot 'DDVT-Toolset.csproj'))
$version = [string]$project.Project.PropertyGroup.Version
if ([string]::IsNullOrWhiteSpace($version)) { throw 'Project version missing.' }

function Set-PageSection([string]$Text, [string]$Name, [string]$Content) {
    $start = "<!-- ${Name}:START -->"
    $end = "<!-- ${Name}:END -->"
    $pattern = [regex]::Escape($start) + '[\s\S]*?' + [regex]::Escape($end)
    if (![regex]::IsMatch($Text, $pattern)) { throw "Missing $Name section." }
    return [regex]::Replace($Text, $pattern, { param($match) $start + "`n" + $Content + "`n" + $end })
}

$build = @"
![Version](https://img.shields.io/badge/Version-$version-087F9C?style=flat-square) ![Windows x64](https://img.shields.io/badge/Windows-x64-087F9C?style=flat-square) ![Languages](https://img.shields.io/badge/Language-EN%20%7C%20DE-087F9C?style=flat-square)

| Build | Details |
| --- | --- |
| Version | $version |
| Platform | Windows x64 |
| Package | Self-contained application |
| Interface | WPF / .NET 11 |
"@
$page = Set-PageSection $page 'BUILD' $build.Trim()
$page = Set-PageSection $page 'CHANGELOG' $changelog
$directory = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Destination))
[IO.Directory]::CreateDirectory($directory) | Out-Null
[IO.File]::WriteAllText($Destination, $page.Trim() + "`n", [Text.UTF8Encoding]::new($false))
if ($UpdateSource) {
    [IO.File]::WriteAllText($templatePath, $page.Trim() + "`n", [Text.UTF8Encoding]::new($false))
}
