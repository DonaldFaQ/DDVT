using System.Runtime.InteropServices;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using DDVT.Toolset.Core.Settings;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Media;

/// <summary>One native MediaInfo handle per open media file.</summary>
internal sealed class MediaInfoSession : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr NewHandle();
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    private delegate IntPtr OpenHandle(IntPtr handle, [MarshalAs(UnmanagedType.LPWStr)] string path);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    private delegate IntPtr SetOption(IntPtr handle, [MarshalAs(UnmanagedType.LPWStr)] string option,
        [MarshalAs(UnmanagedType.LPWStr)] string value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr InformHandle(IntPtr handle, IntPtr reserved);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void CloseHandle(IntPtr handle);

    private sealed class Library
    {
        internal readonly string FilePath;
        internal readonly TempOperation Temp;
        internal readonly IntPtr Module;
        internal readonly NewHandle New;
        internal readonly OpenHandle Open;
        internal readonly SetOption Option;
        internal readonly InformHandle Inform;
        internal readonly CloseHandle Close, Delete;

        internal Library(string sourcePath, string? languageFile)
        {
            Temp = TempArtifactRegistry.BeginOperation();
            FilePath = Path.Combine(Temp.DirectoryPath, "MediaInfo.dll");
            try
            {
                using var source = File.OpenRead(sourcePath);
                using (var destination = File.Create(FilePath))
                    source.CopyTo(destination);
                Module = NativeLibrary.Load(FilePath);
                T Export<T>(string name) where T : Delegate =>
                    Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(Module, name));
                New = Export<NewHandle>("MediaInfo_New");
                Open = Export<OpenHandle>("MediaInfo_Open");
                Option = Export<SetOption>("MediaInfo_Option");
                Inform = Export<InformHandle>("MediaInfo_Inform");
                Close = Export<CloseHandle>("MediaInfo_Close");
                Delete = Export<CloseHandle>("MediaInfo_Delete");
                if (languageFile is not null)
                {
                    IntPtr config = New();
                    if (config == IntPtr.Zero) throw new IOException("MediaInfo handle creation failed.");
                    try { Option(config, "Language", File.ReadAllText(languageFile)); }
                    finally { Delete(config); }
                }
            }
            catch
            {
                if (Module != IntPtr.Zero) NativeLibrary.Free(Module);
                Temp.Dispose();
                throw;
            }
        }

        internal void Dispose() { NativeLibrary.Free(Module); Temp.Dispose(); }
    }

    private static readonly object LibraryGate = new();
    private static readonly Dictionary<string, Library> Libraries = new(StringComparer.OrdinalIgnoreCase);
    private static Library GetLibrary(string? language = null)
    {
        string path = new ToolLocator().Find("MediaInfo.dll")
            ?? throw new FileNotFoundException(T("MediaInfo.dll was not found in the external tools directory."));
        var file = new FileInfo(path);
        string? languageFile = null;
        if (language is not null && Regex.IsMatch(language, @"^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$") &&
            !language.Equals("en", StringComparison.OrdinalIgnoreCase))
        {
            string directory = Path.Combine(AppSettings.ExecutableDirectory, "languages", "MediaInfo");
            string candidate = Path.Combine(directory, language + ".csv");
            if (!File.Exists(candidate) && language.Contains('-'))
                candidate = Path.Combine(directory, language.Split('-')[0] + ".csv");
            if (File.Exists(candidate)) languageFile = candidate;
        }
        long languageStamp = languageFile is null ? 0 : File.GetLastWriteTimeUtc(languageFile).Ticks;
        string key = $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{languageFile}|{languageStamp}";
        lock (LibraryGate)
        {
            if (!Libraries.TryGetValue(key, out var library))
                Libraries.Add(key, library = new Library(path, languageFile));
            return library;
        }
    }

    internal static string LibraryFile => GetLibrary().FilePath;
    internal static string? TryGetLibraryFile()
    {
        try { return LibraryFile; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   BadImageFormatException or DllNotFoundException or EntryPointNotFoundException)
        { return null; }
    }
    internal static void Shutdown()
    {
        lock (LibraryGate)
        {
            foreach (var library in Libraries.Values) library.Dispose();
            Libraries.Clear();
        }
    }

    private readonly Library _library;
    private IntPtr _handle;
    private MediaInfoSession(Library library, string path)
    {
        _library = library;
        _handle = library.New();
        if (_handle == IntPtr.Zero) throw new IOException(T("MediaInfo could not create a handle."));
        if (library.Open(_handle, path) == IntPtr.Zero)
        {
            Dispose();
            throw new IOException(T("MediaInfo could not open the file."));
        }
    }

    internal static async Task<MediaInfoSession> OpenAsync(string path, CancellationToken token, string? language = null)
    {
        token.ThrowIfCancellationRequested();
        var session = await Task.Run(() => new MediaInfoSession(GetLibrary(language), path), CancellationToken.None);
        if (token.IsCancellationRequested) { session.Dispose(); token.ThrowIfCancellationRequested(); }
        return session;
    }

    // The existing callers use MediaInfo's CLI-style output templates.
    // Inform evaluates the same templates against the already-open handle.
    internal Task<ProcessResult> QueryAsync(string[] arguments, CancellationToken cancellationToken, bool complete = false)
    {
        var token = cancellationToken;
        token.ThrowIfCancellationRequested();
        if (_handle == IntPtr.Zero) throw new ObjectDisposedException(nameof(MediaInfoSession));
        bool json = arguments.Any(a => a.Equals("--Output=JSON", StringComparison.OrdinalIgnoreCase));
        string? template = arguments.FirstOrDefault(a => a.StartsWith("--output=", StringComparison.OrdinalIgnoreCase));
        if (!json && template is null) throw new ArgumentException("MediaInfo output template missing.", nameof(arguments));
        _library.Option(_handle, "Complete", json || complete ? "1" : "0");
        _library.Option(_handle, "Inform", json ? "JSON" : template![9..]);
        string output = Marshal.PtrToStringUni(_library.Inform(_handle, IntPtr.Zero)) ?? "";
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new ProcessResult(0, TimeSpan.Zero, output, ""));
    }

    // Return MediaInfo's own standard Text view verbatim, including all tracks.
    internal string ReadNativeTextReport(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_handle == IntPtr.Zero) throw new ObjectDisposedException(nameof(MediaInfoSession));
        _library.Option(_handle, "Complete", "0");
        _library.Option(_handle, "Inform", "Text");
        string report = Marshal.PtrToStringUni(_library.Inform(_handle, IntPtr.Zero)) ?? "";
        token.ThrowIfCancellationRequested();
        return report;
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        _library.Close(_handle);
        _library.Delete(_handle);
        _handle = IntPtr.Zero;
    }
}
