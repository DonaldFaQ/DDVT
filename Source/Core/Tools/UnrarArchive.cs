using System.IO;
using System.Runtime.InteropServices;

namespace DDVT.Toolset.Core.Tools;

/// <summary>Extracts RAR data through the official x64 UnRAR library.</summary>
internal static class UnrarArchive
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct OpenData
    {
        public IntPtr ArcName, ArcNameW;
        public uint OpenMode, OpenResult;
        public IntPtr CmtBuf;
        public uint CmtBufSize, CmtSize, CmtState, Flags;
        public IntPtr Callback, UserData;
        public uint OpFlags;
        public IntPtr CmtBufW, MarkOfTheWeb;
        public uint MaxDiskWrite, MaxAllocate, MaxRuntime;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 20)] public uint[] Reserved;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr OpenArchive(ref OpenData data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CloseArchive(IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int ReadHeader(IntPtr handle, IntPtr header);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int ProcessFile(IntPtr handle, int operation, IntPtr path, IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Callback(uint message, IntPtr user, IntPtr data, IntPtr size);

    internal static void Extract(string archive, string workDirectory, string destination, CancellationToken token,
        IProgress<UpdateProgress>? progress = null)
    {
        string libraryPath = Path.Combine(workDirectory, "unrar-" + Guid.NewGuid().ToString("N") + ".dll");
        using (var resource = typeof(UnrarArchive).Assembly.GetManifestResourceStream("DDVT.UnRAR64.dll")
            ?? throw new InvalidDataException("UnRAR library missing."))
        using (var output = File.Create(libraryPath)) resource.CopyTo(output);
        IntPtr library = NativeLibrary.Load(libraryPath);
        IntPtr name = IntPtr.Zero, header = IntPtr.Zero, handle = IntPtr.Zero;
        try
        {
            T Function<T>(string export) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, export));
            var open = Function<OpenArchive>("RAROpenArchiveEx");
            var close = Function<CloseArchive>("RARCloseArchive");
            var read = Function<ReadHeader>("RARReadHeaderEx");
            var process = Function<ProcessFile>("RARProcessFileW");
            Stream? outputStream = null;
            Exception? callbackError = null;
            Callback callback = (message, _, data, size) =>
            {
                try
                {
                    if (token.IsCancellationRequested) return -1;
                    if (message != 1) return -1;
                    if (outputStream is null) return 1;
                    int count = checked((int)size.ToInt64());
                    byte[] buffer = new byte[count];
                    Marshal.Copy(data, buffer, 0, count);
                    outputStream.Write(buffer);
                    return 1;
                }
                catch (Exception ex) { callbackError = ex; return -1; }
            };
            name = Marshal.StringToHGlobalUni(Path.GetFullPath(archive));
            var options = new OpenData { ArcNameW = name, OpenMode = 1,
                Callback = Marshal.GetFunctionPointerForDelegate(callback), Reserved = new uint[20] };
            handle = open(ref options);
            if (handle == IntPtr.Zero || options.OpenResult != 0) throw new InvalidDataException("Unable to open RAR archive.");
            // RARHeaderDataEx is packed and includes fixed ANSI and UTF-16 names.
            header = Marshal.AllocHGlobal(16384);
            // Read the headers first so progress uses the archive's unpacked sizes.
            ulong expected = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                Marshal.Copy(new byte[16384], 0, header, 16384);
                int status = read(handle, header);
                if (status == 10) break;
                if (status != 0) throw new InvalidDataException("Unable to read RAR header.");
                expected = checked(expected + (uint)Marshal.ReadInt32(header, 6156) +
                    ((ulong)(uint)Marshal.ReadInt32(header, 6160) << 32));
                if (expected > 20UL * 1024 * 1024 * 1024) throw new InvalidDataException("Archive is too large.");
                if (process(handle, 0, IntPtr.Zero, IntPtr.Zero) != 0)
                    throw new InvalidDataException("Unable to skip RAR entry.");
            }
            close(handle);
            handle = IntPtr.Zero;
            options.OpenResult = 0;
            handle = open(ref options);
            if (handle == IntPtr.Zero || options.OpenResult != 0) throw new InvalidDataException("Unable to reopen RAR archive.");
            var reporting = new ArchiveProgress(expected, progress, token);
            string root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
            ulong total = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                Marshal.Copy(new byte[16384], 0, header, 16384);
                int status = read(handle, header);
                if (status == 10) break;
                if (status != 0) throw new InvalidDataException("Unable to read RAR header.");
                string entry = Marshal.PtrToStringUni(IntPtr.Add(header, 4096)) ?? "";
                uint flags = unchecked((uint)Marshal.ReadInt32(header, 6144));
                ulong size = unchecked((uint)Marshal.ReadInt32(header, 6156)) |
                    ((ulong)unchecked((uint)Marshal.ReadInt32(header, 6160)) << 32);
                if (Marshal.ReadInt32(header, 6248) != 0) throw new InvalidDataException("Archive links are not supported.");
                total = checked(total + size);
                if (total > 20UL * 1024 * 1024 * 1024) throw new InvalidDataException("Archive is too large.");
                string target = Path.GetFullPath(Path.Combine(root, entry.Replace('\\', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid archive entry path.");
                if ((flags & 0x20) != 0)
                {
                    if (process(handle, 0, IntPtr.Zero, IntPtr.Zero) != 0) throw new InvalidDataException("Unable to skip RAR directory.");
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
                using var counted = reporting.Wrap(output);
                outputStream = counted;
                status = process(handle, 1, IntPtr.Zero, IntPtr.Zero);
                outputStream = null;
                token.ThrowIfCancellationRequested();
                if (callbackError is not null) throw new IOException("RAR output failed.", callbackError);
                if (status != 0 || (ulong)output.Length != size) throw new InvalidDataException("Unable to extract RAR entry.");
            }
            reporting.Complete();
            GC.KeepAlive(callback);
            close(handle);
            handle = IntPtr.Zero;
        }
        finally
        {
            if (handle != IntPtr.Zero)
                Marshal.GetDelegateForFunctionPointer<CloseArchive>(NativeLibrary.GetExport(library, "RARCloseArchive"))(handle);
            if (header != IntPtr.Zero) Marshal.FreeHGlobal(header);
            if (name != IntPtr.Zero) Marshal.FreeHGlobal(name);
            NativeLibrary.Free(library);
        }
    }
}
