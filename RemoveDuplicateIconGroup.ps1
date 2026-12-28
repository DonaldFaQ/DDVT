param([Parameter(Mandatory=$true)][string]$HostPath)
$ErrorActionPreference = 'Stop'
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class DdvtDuplicateIcons {
 public delegate bool NameCallback(IntPtr m, IntPtr t, IntPtr n, IntPtr p);
 [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryEx(string f,IntPtr h,uint flags);
 [DllImport("kernel32")] static extern IntPtr FindResource(IntPtr h,IntPtr n,IntPtr t);
 [DllImport("kernel32")] static extern IntPtr LoadResource(IntPtr h,IntPtr r);
 [DllImport("kernel32")] static extern IntPtr LockResource(IntPtr r);
 [DllImport("kernel32")] static extern uint SizeofResource(IntPtr h,IntPtr r);
 [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool EnumResourceNames(IntPtr h,IntPtr t,NameCallback cb,IntPtr p);
 [DllImport("kernel32")] static extern bool FreeLibrary(IntPtr h);
 [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr BeginUpdateResource(string f,bool d);
 [DllImport("kernel32")] static extern bool UpdateResource(IntPtr h,IntPtr t,IntPtr n,ushort l,IntPtr data,uint size);
 [DllImport("kernel32")] static extern bool EndUpdateResource(IntPtr h,bool discard);
 static byte[] Read(IntPtr h,int id,int type) {
  var r=FindResource(h,(IntPtr)id,(IntPtr)type); if(r==IntPtr.Zero)return new byte[0];
  var b=new byte[SizeofResource(h,r)]; Marshal.Copy(LockResource(LoadResource(h,r)),b,0,b.Length); return b;
 }
 static int[] Images(byte[] b) {
  if(b.Length<6)return new int[0]; int n=BitConverter.ToUInt16(b,4);
  var a=new int[n];for(int i=0;i<n;i++)a[i]=BitConverter.ToUInt16(b,6+i*14+12);return a;
 }
 public static void Remove(string f) {
  var h=LoadLibraryEx(f,IntPtr.Zero,0x22);if(h==IntPtr.Zero)throw new Exception("Cannot read icon resources");
  var remove=new List<int>();bool duplicate=false;
  try {
   var primary=Images(Read(h,102,14)); var extra=Images(Read(h,32512,14));
   if(primary.Length==0 || primary.Length!=extra.Length)return;
   for(int i=0;i<primary.Length;i++)
    if(Convert.ToBase64String(Read(h,primary[i],3))!=Convert.ToBase64String(Read(h,extra[i],3)))return;
   var used=new HashSet<int>();
   EnumResourceNames(h,(IntPtr)14,(m,t,n,p)=>{
    if(((ulong)n>>16)==0 && n.ToInt32()!=32512) foreach(int i in Images(Read(h,n.ToInt32(),14)))used.Add(i);
    return true;
   },IntPtr.Zero);
   foreach(int i in extra)if(!used.Contains(i))remove.Add(i);
   duplicate=true;
  } finally { FreeLibrary(h); }
  if(!duplicate)return;
  var u=BeginUpdateResource(f,false);if(u==IntPtr.Zero)throw new Exception("Cannot update icon resources");
  try {
   if(!UpdateResource(u,(IntPtr)14,(IntPtr)32512,0,IntPtr.Zero,0))throw new Exception("Cannot remove duplicate icon group");
   foreach(int i in remove)if(!UpdateResource(u,(IntPtr)3,(IntPtr)i,0,IntPtr.Zero,0))throw new Exception("Cannot remove duplicate icon image");
   if(!EndUpdateResource(u,false))throw new Exception("Cannot commit icon resources"); u=IntPtr.Zero;
  } finally {if(u!=IntPtr.Zero)EndUpdateResource(u,true);}
 }
}
"@
[DdvtDuplicateIcons]::Remove($HostPath)