$ErrorActionPreference = 'Stop'
$stage = $PSScriptRoot
$manifest = Get-Content -LiteralPath (Join-Path $stage 'manifest.json') -Raw | ConvertFrom-Json
$source = [IO.Path]::GetFullPath($manifest.Source)
$target = [IO.Path]::GetFullPath($manifest.Target)
$exe = Join-Path $target 'DDVT-Toolset.exe'
$changes = [Collections.Generic.List[object]]::new()
$backupRoot = Join-Path $stage 'backup'
try {
    $payload = Join-Path $stage 'payload'
    if ($source -ne $payload -and -not $source.StartsWith($payload + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid update source.' }
    if (-not (Test-Path -LiteralPath (Join-Path $source 'DDVT-Toolset.exe'))) { throw 'Update executable missing.' }
    Wait-Process -Id $manifest.Pid -ErrorAction SilentlyContinue
    $files = Get-ChildItem -LiteralPath $source -Recurse -File | Sort-Object { $_.Name -eq 'DDVT-Toolset.exe' }
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($source.Length).TrimStart('\')
        $destination = Join-Path $target $relative
        $backup = $null
        if (Test-Path -LiteralPath $destination -PathType Leaf) {
            $backup = Join-Path $backupRoot $relative
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($backup)) | Out-Null
            [IO.File]::Copy($destination, $backup, $false)
        }
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
        $changes.Add(@{ Destination = $destination; Backup = $backup })
        [IO.File]::Copy($file.FullName, $destination, $true)
    }
    [IO.File]::WriteAllText((Join-Path $target '.ddvt-changelog-pending'), [string]$manifest.Version)
    Start-Process -FilePath $exe -WorkingDirectory $target
} catch {
    $failure = $_.Exception.Message
    try { [IO.File]::Delete((Join-Path $target '.ddvt-changelog-pending')) } catch { }
    for ($i = $changes.Count - 1; $i -ge 0; $i--) {
        $change = $changes[$i]
        try {
            if ($change.Backup) { [IO.File]::Copy($change.Backup, $change.Destination, $true) }
            elseif ([IO.File]::Exists($change.Destination)) { [IO.File]::Delete($change.Destination) }
        } catch { $failure += [Environment]::NewLine + $_.Exception.Message }
    }
    Add-Type -AssemblyName System.Windows.Forms
    [void][Windows.Forms.MessageBox]::Show($failure, 'DDVT Update')
    if ([IO.File]::Exists($exe)) { Start-Process -FilePath $exe -WorkingDirectory $target }
    exit 1
}
try { Remove-Item -LiteralPath $stage -Recurse -Force } catch { }
