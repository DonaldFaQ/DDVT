param([Parameter(Mandatory=$true)][string]$HostPath, [Parameter(Mandatory=$true)][string]$IconPath, [int]$GroupId=101, [int]$ImageBase=2000)
$ErrorActionPreference = 'Stop'
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class DdvtIconResource {
 [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
 public static extern IntPtr BeginUpdateResource(string file, bool deleteExisting);
 [DllImport("kernel32.dll", SetLastError=true)]
 public static extern bool UpdateResource(IntPtr handle, IntPtr type, IntPtr name, ushort language, byte[] data, uint size);
 [DllImport("kernel32.dll", SetLastError=true)]
 public static extern bool EndUpdateResource(IntPtr handle, bool discard);
}
"@
$bytes = [IO.File]::ReadAllBytes($IconPath)
if ($bytes.Length -lt 6 -or [BitConverter]::ToUInt16($bytes,0) -ne 0 -or [BitConverter]::ToUInt16($bytes,2) -ne 1) { throw 'Invalid ICO file.' }
$count = [BitConverter]::ToUInt16($bytes,4)
if ($count -eq 0 -or 6 + 16 * $count -gt $bytes.Length) { throw 'Invalid ICO directory.' }
$group = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($group)
$writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]$count)
$handle = [DdvtIconResource]::BeginUpdateResource($HostPath, $false)
if ($handle -eq [IntPtr]::Zero) { throw "BeginUpdateResource failed: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())" }
try {
 for ($i=0; $i -lt $count; $i++) {
  $entry = 6 + 16 * $i
  $size = [BitConverter]::ToUInt32($bytes, $entry+8)
  $offset = [BitConverter]::ToUInt32($bytes, $entry+12)
  if ([long]$offset + $size -gt $bytes.Length) { throw 'Invalid ICO image.' }
  $image = [byte[]]::new($size)
  [Array]::Copy($bytes, [long]$offset, $image, 0L, [long]$size)
  $id = $ImageBase + $i
  if (-not [DdvtIconResource]::UpdateResource($handle,[IntPtr]3,[IntPtr]$id,0,$image,$size)) { throw "Update icon failed: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())" }
  $writer.Write($bytes, $entry, 12); $writer.Write([UInt16]$id)
 }
 $writer.Flush(); $data=$group.ToArray()
 if (-not [DdvtIconResource]::UpdateResource($handle,[IntPtr]14,[IntPtr]$GroupId,0,$data,$data.Length)) { throw "Update group failed: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())" }
 $ok=[DdvtIconResource]::EndUpdateResource($handle,$false); $handle=[IntPtr]::Zero
 if (-not $ok) { throw "Commit resource failed: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())" }
} finally {
 if ($handle -ne [IntPtr]::Zero) { [DdvtIconResource]::EndUpdateResource($handle,$true) | Out-Null }
 $writer.Dispose(); $group.Dispose()
}