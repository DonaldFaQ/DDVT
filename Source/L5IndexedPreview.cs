using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

/// <summary>One isolated, indexed decoder per L5 monitor. Native faults stay in the worker.</summary>
internal sealed class L5IndexedPreview : IDisposable
{
    /// <summary>Keep indexing in the background while a temporary FFmpeg preview is available.</summary>
    internal static async Task<BitmapSource?> RenderWithFallbackAsync(
        Func<CancellationToken, Task<BitmapSource?>> indexed,
        Func<CancellationToken, Task<BitmapSource?>> fallback, CancellationToken token,
        Action<BitmapSource>? indexedReady = null)
    {
        var indexTask = indexed(token);
        var grace = Task.Delay(150, token);
        if (await Task.WhenAny(indexTask, grace) == indexTask)
            return await indexTask ?? await fallback(token);
        token.ThrowIfCancellationRequested();

        using var fallbackCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var fallbackTask = fallback(fallbackCancellation.Token);
        if (await Task.WhenAny(indexTask, fallbackTask) == indexTask)
        {
            var image = await indexTask;
            if (image is null) return await fallbackTask;
            fallbackCancellation.Cancel();
            _ = ObserveAsync(fallbackTask);
            return image;
        }
        // The decoder keeps working after the temporary image is returned.
        var temporary = await fallbackTask;
        if (indexTask.IsCompletedSuccessfully) return indexTask.Result ?? temporary;
        _ = FinishIndexAsync();
        return temporary;

        async Task FinishIndexAsync()
        {
            try
            {
                var image = await indexTask;
                if (image is not null && !token.IsCancellationRequested) indexedReady?.Invoke(image);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }

        static async Task ObserveAsync(Task<BitmapSource?> task)
        {
            try { await task; }
            catch (OperationCanceledException) { }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }
    }

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _state = new();
    private Process? _worker;
    private TempOperation? _temp;
    private LsmashIndexCache.Lease? _indexLease;
    private string? _key, _failedKey;
    private readonly Dictionary<(string Source, long Frame, bool Quality), BitmapSource> _frames = new();
    private readonly Dictionary<(string Source, long Frame, bool Quality), BitmapSource> _nativeFrames = new();
    private bool _disposed;
    internal event Action<bool>? BusyChanged;
    internal event Action<double?>? IndexProgressChanged;

    internal async Task<BitmapSource?> RenderAsync(VideoAnalysisResult video, string source, long frame, CancellationToken token, bool reportProgress = true, bool fullQuality = true, bool nativeResolution = false, bool thumbnail = false)
    {
        // Native Profile 5 screenshots use libplacebo. Preview uses the indexed base image.
        if ((nativeResolution && ActiveAreaPreviewService.IsDolbyVisionProfile5(video) &&
             DDVT.Toolset.Core.Settings.ProcessingSettings.RenderDolbyVisionProfile5ScreenshotsInSdr) ||
            !File.Exists(source) || Path.GetExtension(source).Equals(".iso", StringComparison.OrdinalIgnoreCase) ||
            frame < 1 || frame > int.MaxValue) return null;
        var file = new FileInfo(source);
        string key = source + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks + "|" + video.SelectedVideoStreamIndex + "|" + video.StreamLayout?.BaseLayerIndex + "|" +
            video.DetectedFormat + "|" + video.Resolution + "|" + nativeResolution + "|" + thumbnail;
        await _gate.WaitAsync(token);
        bool showProgress = reportProgress || _worker is null;
        try
        {
            if (_disposed || _failedKey == key) return null;
            var frameKey = (key, frame, fullQuality);
            var cache = nativeResolution ? _nativeFrames : _frames;
            if (cache.TryGetValue(frameKey, out var cached)) return cached;
            if (showProgress) BusyChanged?.Invoke(true);
            var image = await Task.Run(() => ReadFrame(video, source, key, frame, fullQuality, nativeResolution, thumbnail), CancellationToken.None);
            token.ThrowIfCancellationRequested();
            if (image is not null)
            {
                if (cache.Count >= (nativeResolution ? 2 : 4)) cache.Clear();
                cache[frameKey] = image;
            }
            return image;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception or
            EndOfStreamException or ArgumentException or ObjectDisposedException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            lock (_state) { CloseWorker(); _failedKey = key; }
            return null;
        }
        finally { if (showProgress) BusyChanged?.Invoke(false); _gate.Release(); }
    }

    private BitmapSource? ReadFrame(VideoAnalysisResult video, string source, string key, long frame, bool fullQuality, bool nativeResolution, bool thumbnail)
    {
        lock (_state)
        {
            if (_disposed) return null;
            if (_key != key || _worker is null || _worker.HasExited)
            {
                CloseWorker();
                var tools = new ToolLocator().ToolsRoot;
                string dll = Path.Combine(tools, "AviSynth.dll");
                string plugin = Path.Combine(tools, "AviSynth", "LSMASHSource.dll");
                if (!File.Exists(dll) || !File.Exists(plugin)) { _failedKey = key; return null; }
                _temp = TempArtifactRegistry.BeginOperation();
                string script = Path.Combine(_temp.DirectoryPath, "monitor.avs");
                int? indexStream = video.SelectedVideoStreamIndex ?? video.StreamLayout?.BaseLayerIndex;
                _indexLease = LsmashIndexCache.Acquire(source, indexStream, "preview-" + nativeResolution + "-" + thumbnail);
                string index = _indexLease.Path;
                static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
                bool hlg = video.DetectedFormat.Contains("HLG", StringComparison.OrdinalIgnoreCase);
                bool hdr = !ActiveAreaPreviewService.IsDolbyVisionProfile5(video) &&
                    (video.HasPqSignal || video.HasHdr10Base || hlg || video.HasDolbyVision);
                var size = Regex.Match(video.Resolution, @"(\d+)\s*[×x]\s*(\d+)");
                int width = size.Success && int.TryParse(size.Groups[1].Value, out int w) && w > 0 ? w : 1920;
                int height = size.Success && int.TryParse(size.Groups[2].Value, out int h) && h > 0 ? h : 1080;
                double scale = Math.Min(1, (thumbnail ? 160.0 : 1920.0) / Math.Max(width, height * 16.0 / 9));
                int rw = Math.Max(2, (int)(width * scale) / 2 * 2);
                int rh = Math.Max(2, (int)(height * scale) / 2 * 2);
                int? stream = video.SelectedVideoStreamIndex ?? video.StreamLayout?.BaseLayerIndex;
                string select = stream.HasValue ? ", stream_index=" + stream.Value.ToString(CultureInfo.InvariantCulture) : "";
                string avs = "LoadPlugin(" + Quote(plugin) + ")\r\n" +
                    "LWLibavVideoSource(" + Quote(source) + ", cache=true, cachefile=" + Quote(index) + ", indexingpr=true" + select + ")\r\n" +
                    (ActiveAreaPreviewService.IsDolbyVisionProfile5(video) ? "ConvertBits(8)\r\n" : "") +
                    (nativeResolution ? "" : $"Spline36Resize({rw}, {rh})\r\n") +
                    (hdr ? "ConvertToRGB48(matrix=\"Rec2020\")\r\n" : "ConvertToRGB32(matrix=\"Rec709\")\r\n");
                File.WriteAllText(script, avs, new UTF8Encoding(false));
                string exe = Environment.ProcessPath ?? throw new IOException("Missing executable path.");
                var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (string arg in new[] { "--ddvt-l5-frame-worker", dll, script, hdr ? (hlg ? "hlg" : "pq") : "sdr" })
                    start.ArgumentList.Add(arg);
                _worker = Process.Start(start) ?? throw new IOException("Could not start frame worker.");
                _ = ReadIndexProgressAsync(_worker);
                _key = key;
            }
            _worker.StandardInput.WriteLine((frame - 1).ToString(CultureInfo.InvariantCulture) + (fullQuality ? " 1" : " 0"));
            _worker.StandardInput.Flush();
            using var reader = new BinaryReader(_worker.StandardOutput.BaseStream, Encoding.UTF8, true);
            if (!reader.ReadBoolean()) throw new IOException(reader.ReadString());
            int widthOut = reader.ReadInt32(), heightOut = reader.ReadInt32();
            if (widthOut <= 0 || heightOut <= 0 || widthOut > 8192 || heightOut > 8192)
                throw new IOException("Invalid frame dimensions.");
            int length = checked(widthOut * heightOut * 4);
            byte[] pixels = reader.ReadBytes(length);
            if (pixels.Length != length) throw new EndOfStreamException();
            var bitmap = BitmapSource.Create(widthOut, heightOut, 96, 96, PixelFormats.Bgr32, null, pixels, widthOut * 4);
            bitmap.Freeze();
            ActiveAreaPreviewService.RegisterPreviewFrame(bitmap, video, frame);
            if (!ActiveAreaPreviewService.IsDolbyVisionProfile5(video) &&
                (video.HasPqSignal || video.HasHdr10Base || video.HasDolbyVision || video.DetectedFormat.Contains("HLG", StringComparison.OrdinalIgnoreCase)))
                ActiveAreaPreviewService.RegisterToneMapping(bitmap, "Reinhard (luminance)");
            return bitmap;
        }
    }

    private async Task ReadIndexProgressAsync(Process worker)
    {
        var buffer = new char[256];
        string pending = "";
        try
        {
            int count;
            while ((count = await worker.StandardError.ReadAsync(buffer.AsMemory())) > 0)
            {
                pending += new string(buffer, 0, count);
                int end;
                while ((end = pending.IndexOfAny(['\r', '\n'])) >= 0)
                {
                    string line = pending[..end];
                    pending = pending[(end + 1)..];
                    var match = Regex.Match(line, @"(?:Creating lwi index file|Parsing input file)\s+(\d{1,3})%");
                    if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out double value))
                    {
                        double percent = Math.Clamp(value, 0, 100);
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            if (ReferenceEquals(_worker, worker)) IndexProgressChanged?.Invoke(percent);
                        });
                    }
                }
                if (pending.Length > 4096) pending = pending[^256..];
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private void CloseWorker(bool sourceChanged = false)
    {
        if (_worker is not null)
        {
            try { if (!_worker.HasExited) { _worker.Kill(true); _worker.WaitForExit(3000); } }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            _worker.Dispose(); _worker = null;
        }
        _indexLease?.Release(sourceChanged); _indexLease = null;
        _temp?.Dispose(); _temp = null; _key = null;
    }

    internal void Reset()
    {
        var worker = _worker;
        try { if (worker is not null && !worker.HasExited) worker.Kill(true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        lock (_state) { CloseWorker(); _failedKey = null; }
    }

    public void Dispose()
    {
        _disposed = true;
        Reset();
    }
}

/// <summary>Binary frame server. Runs only in the isolated worker process.</summary>
internal static class L5AviSynthWorker
{
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct AvsValue
    {
        [FieldOffset(0)] public short Type;
        [FieldOffset(2)] public short ArraySize;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CreateEnv(int version);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FreeEnv(IntPtr env);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate AvsValue Invoke(IntPtr env, IntPtr name, AvsValue value, IntPtr names);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr TakeClip(AvsValue value, IntPtr env);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FreeValue(AvsValue value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FreePtr(IntPtr ptr);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetFrame(IntPtr clip, int n);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetVideoInfo(IntPtr clip);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetPlaneInt(IntPtr frame, int plane);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetPlanePtr(IntPtr frame, int plane);

    internal static int Run(string[] args)
    {
        using var output = new BinaryWriter(Console.OpenStandardOutput(), Encoding.UTF8, true);
        IntPtr env = IntPtr.Zero, clip = IntPtr.Zero;
        FreeEnv? freeEnv = null; FreePtr? freeClip = null;
        try
        {
            if (args.Length != 4) throw new IOException("Invalid worker arguments.");
            IntPtr library = NativeLibrary.Load(args[1]);
            T Export<T>(string name) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
            var create = Export<CreateEnv>("avs_create_script_environment");
            freeEnv = Export<FreeEnv>("avs_delete_script_environment");
            var invoke = Export<Invoke>("avs_invoke");
            var take = Export<TakeClip>("avs_take_clip");
            var freeValue = Export<FreeValue>("avs_release_value");
            freeClip = Export<FreePtr>("avs_release_clip");
            var getFrame = Export<GetFrame>("avs_get_frame");
            var getInfo = Export<GetVideoInfo>("avs_get_video_info");
            var freeFrame = Export<FreePtr>("avs_release_video_frame");
            var rowSize = Export<GetPlaneInt>("avs_get_row_size_p");
            var pitch = Export<GetPlaneInt>("avs_get_pitch_p");
            var height = Export<GetPlaneInt>("avs_get_height_p");
            var read = Export<GetPlanePtr>("avs_get_read_ptr_p");
            env = create(3);
            if (env == IntPtr.Zero) throw new IOException("AviSynth initialization failed.");
            IntPtr name = Marshal.StringToCoTaskMemUTF8("Import");
            IntPtr path = Marshal.StringToCoTaskMemUTF8(args[2]);
            try
            {
                var arguments = Marshal.AllocCoTaskMem(32);
                AvsValue value;
                try
                {
                    Marshal.StructureToPtr(new AvsValue { Type = (short)'s', Pointer = path }, arguments, false);
                    Marshal.StructureToPtr(new AvsValue { Type = (short)'b', Pointer = new IntPtr(1) }, IntPtr.Add(arguments, 16), false);
                    value = invoke(env, name, new AvsValue { Type = (short)'a', ArraySize = 2, Pointer = arguments }, IntPtr.Zero);
                }
                finally { Marshal.FreeCoTaskMem(arguments); }
                if (value.Type == 'e') throw new IOException(Marshal.PtrToStringAnsi(value.Pointer) ?? "AviSynth import failed.");
                if (value.Type != 'c') throw new IOException("AviSynth did not return a clip.");
                clip = take(value, env);
                freeValue(value);
            }
            finally { Marshal.FreeCoTaskMem(name); Marshal.FreeCoTaskMem(path); }
            if (args[3] == "timing")
            {
                IntPtr info = getInfo(clip);
                if (info == IntPtr.Zero) throw new IOException("AviSynth video information unavailable.");
                int numerator = Marshal.ReadInt32(info, 8);
                int denominator = Marshal.ReadInt32(info, 12);
                int frames = Marshal.ReadInt32(info, 16);
                byte[] timing = Encoding.UTF8.GetBytes(FormattableString.Invariant($"{frames}|{numerator}|{denominator}"));
                using var stdout = Console.OpenStandardOutput();
                stdout.Write(timing);
                stdout.Flush();
                return 0;
            }
            string? line;
            while ((line = Console.ReadLine()) is not null)
            {
                var request = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (request.Length == 0 || !int.TryParse(request[0], NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 0)
                    throw new IOException("Invalid frame number.");
                bool small = request.Length > 1 && request[1] == "0";
                IntPtr frame = getFrame(clip, n);
                if (frame == IntPtr.Zero) throw new IOException("AviSynth frame unavailable.");
                try
                {
                    bool hdr = args[3] != "sdr";
                    int bytes = hdr ? 6 : 4;
                    int width = rowSize(frame, 0) / bytes, rows = height(frame, 0), stride = pitch(frame, 0);
                    if (width <= 0 || rows <= 0 || width > 8192 || rows > 8192) throw new IOException("Invalid AviSynth frame.");
                    IntPtr ptr = read(frame, 0);
                    if (ptr == IntPtr.Zero) throw new IOException("AviSynth frame has no pixels.");
                    double scale = small ? Math.Min(1, Math.Min(960.0 / width, 540.0 / rows)) : 1;
                    int outWidth = Math.Max(1, (int)Math.Round(width * scale));
                    int outHeight = Math.Max(1, (int)Math.Round(rows * scale));
                    byte[] row = new byte[width * bytes], pixels = new byte[checked(outWidth * outHeight * 4)];
                    for (int y = 0; y < outHeight; y++)
                    {
                        // Packed AviSynth RGB is bottom-up.
                        int sourceY = rows - 1 - Math.Min(rows - 1, (int)((y + 0.5) * rows / outHeight));
                        Marshal.Copy(IntPtr.Add(ptr, sourceY * stride), row, 0, row.Length);
                        int dest = y * outWidth * 4;
                        if (!hdr && outWidth == width) { Buffer.BlockCopy(row, 0, pixels, dest, row.Length); continue; }
                        for (int x = 0; x < outWidth; x++)
                        {
                            int sourceX = Math.Min(width - 1, (int)((x + 0.5) * width / outWidth));
                            int i = sourceX * bytes;
                            if (!hdr)
                            {
                                pixels[dest++] = row[i]; pixels[dest++] = row[i+1];
                                pixels[dest++] = row[i+2]; pixels[dest++] = 255;
                                continue;
                            }
                            double b = DecodeSample(row[i] | row[i+1] << 8, args[3]);
                            double g = DecodeSample(row[i+2] | row[i+3] << 8, args[3]);
                            double r = DecodeSample(row[i+4] | row[i+5] << 8, args[3]);
                            double rr = 1.6605*r - 0.5876*g - 0.0728*b;
                            double gg = -0.1246*r + 1.1329*g - 0.0083*b;
                            double bb = -0.0182*r - 0.1006*g + 1.1187*b;
                            double exposure = 1.0 / (1.0 + Math.Max(0, 0.2126*rr + 0.7152*gg + 0.0722*bb));
                            pixels[dest++] = Encode(bb * exposure); pixels[dest++] = Encode(gg * exposure);
                            pixels[dest++] = Encode(rr * exposure); pixels[dest++] = 255;
                        }
                    }
                    output.Write(true); output.Write(outWidth); output.Write(outHeight); output.Write(pixels); output.Flush();
                }
                finally { freeFrame(frame); }
            }
            return 0;
        }
        catch (Exception ex)
        {
            try { output.Write(false); output.Write(ex.Message); output.Flush(); } catch { }
            return 1;
        }
        finally
        {
            if (clip != IntPtr.Zero) freeClip?.Invoke(clip);
            if (env != IntPtr.Zero) freeEnv?.Invoke(env);
        }
    }

    private static readonly Lazy<double[]> PqSamples = new(() =>
        Enumerable.Range(0, 65536).Select(i => Decode(i / 65535.0, "pq")).ToArray());
    private static readonly Lazy<double[]> HlgSamples = new(() =>
        Enumerable.Range(0, 65536).Select(i => Decode(i / 65535.0, "hlg")).ToArray());
    private static readonly Lazy<byte[]> SrgbSamples = new(() =>
        Enumerable.Range(0, 65536).Select(i => EncodeValue(i / 65535.0)).ToArray());

    private static double DecodeSample(int sample, string mode) =>
        (mode == "hlg" ? HlgSamples.Value : PqSamples.Value)[sample];

    private static double Decode(double v, string mode)
    {
        if (mode == "hlg") return (v <= 0.5 ? v*v/3 : (Math.Exp((v-0.55991073)/0.17883277)+0.28466892)/12) * 10;
        double p = Math.Pow(v, 1.0/78.84375);
        return 100 * Math.Pow(Math.Max(0, p-0.8359375) / Math.Max(1e-9, 18.8515625-18.6875*p), 1.0/0.1593017578125);
    }
    private static byte Encode(double v) => SrgbSamples.Value[(int)(Math.Clamp(v, 0, 1) * 65535)];
    private static byte EncodeValue(double v)
    {
        v = Math.Clamp(v, 0, 1);
        double s = v <= 0.0031308 ? 12.92*v : 1.055*Math.Pow(v, 1/2.4)-0.055;
        return (byte)Math.Clamp((int)Math.Round(s*255), 0, 255);
    }
}



