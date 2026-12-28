param([Parameter(Mandatory)][string]$SourceRoot, [Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference = 'Stop'
try {
    $vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (!(Test-Path -LiteralPath $vswhere)) { exit 20 }
    $vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) { exit 20 }
    $msbuild = Get-ChildItem (Join-Path $vs 'MSBuild\Current\Bin') -Filter MSBuild.exe -File | Select-Object -First 1
    $vc = Get-ChildItem (Join-Path $vs 'MSBuild\Microsoft\VC') -Directory | Sort-Object Name -Descending | Select-Object -First 1
    if (!$msbuild -or !$vc) { exit 20 }
    $toolsets = Join-Path $vc.FullName 'Platforms\x64\PlatformToolsets'
    $toolset = Get-ChildItem $toolsets -Directory -ErrorAction SilentlyContinue |
        Where-Object Name -Match '^v\d+$' | Sort-Object { [int]$_.Name.Substring(1) } -Descending | Select-Object -First 1
    if (!$toolset) { exit 20 }
    $solution = Join-Path $SourceRoot 'build\msvc14\gpac_mp4box_mini.sln'
    if (!(Test-Path -LiteralPath $solution)) { throw 'GPAC MP4Box solution missing.' }
    foreach ($project in Get-ChildItem (Split-Path $solution) -Filter '*.vcxproj' -File) {
        $text = [IO.File]::ReadAllText($project.FullName)
        $text = $text.Replace('MultiThreadedDLL', 'MultiThreaded')
        [IO.File]::WriteAllText($project.FullName, $text)
    }
    & $msbuild.FullName $solution '/m' '/t:Rebuild' '/p:Configuration=Release - MP4Box_only' '/p:Platform=x64' ("/p:PlatformToolset=" + $toolset.Name)
    if ($LASTEXITCODE -ne 0) { exit 21 }
    $exe = Get-ChildItem (Join-Path $SourceRoot 'bin') -Recurse -Filter MP4Box.exe -File | Select-Object -First 1
    if (!$exe) { throw 'MP4Box build output missing.' }
    $dumpbin = Get-ChildItem (Join-Path $vs 'VC\Tools\MSVC') -Recurse -Filter dumpbin.exe -File |
        Where-Object FullName -Match 'Hostx64\\x64\\dumpbin.exe$' | Select-Object -First 1
    if (!$dumpbin) { throw 'dumpbin missing.' }
    $dependencies = & $dumpbin.FullName /DEPENDENTS $exe.FullName
    if ($LASTEXITCODE -ne 0) { throw 'Dependency inspection failed.' }
    foreach ($line in $dependencies) {
        if ($line -match '^\s*([A-Za-z0-9_.-]+\.dll)\s*$') {
            $dll = $Matches[1]
            if ($dll -notmatch '^(api-ms-|ext-ms-)' -and !(Test-Path -LiteralPath (Join-Path ([Environment]::SystemDirectory) $dll))) {
                throw ("Non-system DLL dependency: " + $dll)
            }
        }
    }
    Copy-Item -LiteralPath $exe.FullName -Destination $OutputFile
    exit 0
} catch {
    [Console]::Error.WriteLine($_.ToString())
    exit 21
}