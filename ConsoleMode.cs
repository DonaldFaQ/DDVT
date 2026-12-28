using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

internal static class ConsoleMode
{
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(uint id);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AllocConsole();
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int id);
    [DllImport("kernel32.dll")] private static extern uint GetFileType(IntPtr handle);

    internal static bool Requested(string[] args) => args.Any(a =>
        a.Equals("--cli", StringComparison.OrdinalIgnoreCase) || a.Equals("-o", StringComparison.OrdinalIgnoreCase));

    internal static void Open()
    {
        var stdout = GetStdHandle(-11);
        bool hasOutput = stdout != IntPtr.Zero && stdout != new IntPtr(-1) && GetFileType(stdout) != 0;
        if ((!hasOutput || GetFileType(stdout) == 2) && !AttachConsole(uint.MaxValue) && !hasOutput) AllocConsole();
        Console.OutputEncoding = Encoding.UTF8;
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
    }

    private sealed class UsageException(string message) : Exception(message);
    private sealed record Arguments(string Module, string Source, string? Output, Dictionary<string,string?> Options)
    {
        public bool Has(string key) => Options.ContainsKey(key);
        public string? Get(string key) => Options.GetValueOrDefault(key);
    }

    private static readonly Dictionary<string, string[]> Schemas = new(StringComparer.OrdinalIgnoreCase)
    {
        ["-inject"] = ["-i=", "--hdr=", "--delay=", "--area=", "--fps=", "--l6=", "--scfix", "--no-scfix", "--nohdr", "--nodv", "--el=", "--custom=", "--last", "--raw", "--cm="],
        ["-demux"] = ["--bl", "--el", "--rpu", "--hdr", "--conv=", "--crop", "--gen", "--cm=", "--skip", "--nohdr"],
        ["-remove"] = ["--dv", "--hdr"],
        ["-hybrid"] = ["-i=", "--dv=", "--hdr=", "--cm=", "--delay=", "--area=", "--fps=", "--l6=", "--scfix", "--no-scfix", "--raw"],
        ["-mkvtomp4"] = ["--audio=", "--fakep5", "--fakep8", "--p7-dual-track"],
        ["-generate"] = ["--type=", "--area=", "--crop", "--fps=", "--display=", "--denoise=", "--tune=", "--frames", "--l6", "--l9", "--nol2", "--validate-xml", "--trim-template=", "--original-rpu=", "--scenes=", "--mux", "--xml", "--plot", "--device=", "--metric=", "--threshold=", "--minlen=", "--probes=", "--sample=", "--scale=", "--no-crop", "--json"],
        ["-mediainfo"] = ["--activearea", "--scenecuts", "--playlist="],
    };

    private static Arguments Parse(string[] args)
    {
        var modules = args.Where(a => Schemas.ContainsKey(a)).Select(a => a.ToLowerInvariant()).ToArray();
        if (modules.Length == 0) throw new UsageException(T("Select a module with a module switch."));
        if (modules.Length != 1) throw new UsageException(T("Only one module can be selected."));
        string module = modules[0];
        string? source = null, output = null;
        var options = new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase);
        var schema = Schemas[module];
        // Parse again with the selected module's value requirements.
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.Equals("--cli", StringComparison.OrdinalIgnoreCase) || arg.Equals(module, StringComparison.OrdinalIgnoreCase)) continue;
            if (arg.Equals("-i", StringComparison.OrdinalIgnoreCase) && source is null)
            {
                source = Value(args, ref i, arg);
                continue;
            }
            if (arg.Equals("-o", StringComparison.OrdinalIgnoreCase))
            {
                if (output != null) throw new UsageException(T("The output option may only be specified once."));
                output = Value(args, ref i, arg); continue;
            }
            if (arg.StartsWith('-'))
            {
                var definition = schema.FirstOrDefault(s => s.TrimEnd('=').Equals(arg, StringComparison.OrdinalIgnoreCase));
                if (definition == null) throw new UsageException(T("Unknown or unsupported option for {0}: {1}", module, arg));
                if (options.ContainsKey(arg)) throw new UsageException(T("Duplicate option: {0}", arg));
                bool fileOption = definition.EndsWith('=') &&
                    (arg.Equals("-i", StringComparison.OrdinalIgnoreCase) ||
                     arg.Equals("--custom", StringComparison.OrdinalIgnoreCase) ||
                     arg.Equals("--scenes", StringComparison.OrdinalIgnoreCase) ||
                     (module == "-inject" && (arg.Equals("--hdr", StringComparison.OrdinalIgnoreCase) || arg.Equals("--el", StringComparison.OrdinalIgnoreCase))));
                if (fileOption && !arg.Equals("-i", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length || !args[i + 1].Equals("-i", StringComparison.OrdinalIgnoreCase))
                        throw new UsageException(T("Use -i before each input file."));
                    i++;
                }
                options.Add(arg, definition.EndsWith('=') ? Value(args, ref i, arg, allowNegative: arg.Equals("--delay", StringComparison.OrdinalIgnoreCase)) : null);
            }
            else throw new UsageException(T("Use -i before each input file."));
        }
        if (source == null) throw new UsageException(T("A source file is required."));
        if (!File.Exists(source) && !(module == "-mediainfo" && BluRayPlaylists.IsSource(source))) throw new UsageException(T("Source file not found: {0}", source));
        if (module != "-mediainfo" && output == null) throw new UsageException(T("An output path is required. Use -o <path>."));
        if (output != null)
        {
            source = Path.GetFullPath(source); output = Path.GetFullPath(output);
            if (source.Equals(output, StringComparison.OrdinalIgnoreCase)) throw new UsageException(T("The output must differ from the source."));
            if (File.Exists(output)) throw new UsageException(T("The output already exists: {0}", output));
        }
        return new(module, Path.GetFullPath(source), output, options);
    }

    private static string Value(string[] args, ref int index, string option, bool allowNegative = false)
    {
        if (++index >= args.Length || string.IsNullOrWhiteSpace(args[index]) ||
            args[index].StartsWith('-') && !(allowNegative && int.TryParse(args[index], out _)))
            throw new UsageException(T("Missing value for {0}.", option));
        return args[index];
    }

    private static string Choice(Arguments a, string key, string fallback, params string[] choices)
    {
        string value = a.Get(key)?.ToLowerInvariant() ?? fallback;
        if (!choices.Contains(value, StringComparer.OrdinalIgnoreCase))
            throw new UsageException(T("Invalid value for {0}: {1}. Allowed: {2}", key, value, string.Join(", ", choices)));
        return value;
    }

    private static ActiveArea? Area(Arguments a, VideoAnalysisResult video)
    {
        string value = a.Get("--area") ?? "keep";
        if (value.Equals("keep", StringComparison.OrdinalIgnoreCase)) return null;
        if (value.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return video.DetectedAreaValues ?? throw new UsageException(T("Active Area could not be determined."));
        var parts = value.Split(',');
        if (parts.Length != 4 || parts.Any(p => !int.TryParse(p, out int n) || n < 0))
            throw new UsageException(T("Use --area keep, auto or L,T,R,B with non-negative integers."));
        var n = parts.Select(int.Parse).ToArray();
        return new(n[0], n[1], n[2], n[3]);
    }

    internal static async Task<int> RunAsync(string[] args, CancellationToken token)
    {
        Open();
        Console.WriteLine("DDVT Toolset " + DdvtVersion.Display);
        if (args.Contains("/?")) { Console.WriteLine(Help()); return 0; }
        try
        {
            var a = Parse(args);
            TempArtifactRegistry.Initialize();
            var tools = new ToolLocator();
            var runner = new ProcessRunner { CaptureFileToolProgress = true, ReportFfmpegProgress = true };
            object sync = new();
            int last = -1;
            void Progress(int percent, bool complete = false)
            {
                lock (sync)
                {
                    percent = complete ? 100 : Math.Clamp(percent, 0, 99);
                    if (percent <= last) return;
                    last = percent;
                    string bar = "[" + new string('=', percent / 5) + new string('-', 20 - percent / 5) + $"] {percent,3}%";
                    if (Console.IsOutputRedirected) Console.WriteLine(bar);
                    else Console.Write("\r" + bar);
                }
            }
            long frames = 0;
            runner.OutputReceived += (_, e) =>
            {
                string line = Regex.Replace(e.Text, @"\x1B\[[0-?]*[ -/]*[@-~]", "").Trim();
                string tool = Path.GetFileNameWithoutExtension(e.ExecutablePath).ToLowerInvariant();
                if (tool == "ffmpeg" && frames > 0 && Regex.Match(line, @"^frame=\s*(\d+)") is { Success: true } fm &&
                    long.TryParse(fm.Groups[1].Value, out long frame)) Progress((int)(frame * 100d / frames));
                else if (tool is "dovi_tool" or "hdr10plus_tool" or "mkvmerge" or "mkvextract" or "mp4box" &&
                    Regex.Match(line, @"(?<![\d.,])(\d{1,3}(?:[.,]\d+)?)\s*%") is { Success: true } pm &&
                    double.TryParse(pm.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct) && pct <= 100)
                    Progress((int)pct);
            };
            Progress(0);
            using var discMount = a.Module == "-mediainfo" && BluRayPlaylists.IsSource(a.Source)
                ? BluRayIsoMounts.AcquireIso(a.Source) : null;
            if (a.Module == "-mediainfo" && BluRayPlaylists.IsSource(a.Source))
            {
                var (disc, playlists) = BluRayPlaylists.Read(a.Source);
                using (disc)
                {
                    if (playlists.Count == 0) throw new UsageException(T("No Blu-ray playlists found."));
                    string? requested = a.Get("--playlist");
                    string name = requested is null ? "" : Path.GetFileName(requested);
                    if (name.Length > 0 && !name.EndsWith(".mpls", StringComparison.OrdinalIgnoreCase)) name += ".mpls";
                    var selected = requested is null ? playlists[0] :
                        playlists.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                        ?? throw new UsageException(T("The requested Blu-ray playlist was not found: {0}", requested));
                    string clip = disc.Resolve(selected);
                    BluRayPlaylists.MarkClip(clip, a.Source, selected);
                    a = a with { Source = clip };
                }
            }
            else if (a.Has("--playlist"))
                throw new UsageException(T("The playlist option requires a Blu-ray source."));
            var identity = await new MediaFileIdentityProvider().CreateAsync(a.Source, token);
            bool bin = Path.GetExtension(a.Source).Equals(".bin", StringComparison.OrdinalIgnoreCase);

            VideoAnalysisResult? video = bin ? null : await new VideoAnalyzer(tools, runner, "CLI").AnalyzeAsync(a.Source, token,
                analyzeActiveArea: string.Equals(a.Get("--area"), "auto", StringComparison.OrdinalIgnoreCase) || a.Has("--activearea"));
            if (video != null) long.TryParse(video.FrameCount, out frames);
            if (a.Output is { } dest && a.Module is not "-demux" && !Directory.Exists(Path.GetDirectoryName(dest)))
                throw new UsageException(T("Output folder not found: {0}", Path.GetDirectoryName(dest) ?? ""));
            int delay = 0;
            if (a.Get("--delay") is { } d && !int.TryParse(d, out delay))
                throw new UsageException(T("Invalid value for {0}: {1}. Allowed: {2}", "--delay", d, "integer"));
            string? fps = a.Has("--fps") ? Choice(a, "--fps", "keep", "keep", "23.976", "24", "25") switch
                { "23.976" => "24000/1001", "24" => "24", "25" => "25", _ => null } : null;
            int l6 = a.Has("--l6") ? Choice(a, "--l6", "keep", "keep", "v2r", "r2v") switch { "v2r" => 1, "r2v" => 2, _ => 0 } : 0;
            if (a.Has("--scfix") && a.Has("--no-scfix")) throw new UsageException(T("Conflicting options: {0}", "--scfix / --no-scfix"));
            switch (a.Module)
            {
                case "-demux":
                {
                    if (a.Output == null || !Directory.Exists(a.Output)) throw new UsageException(T("Select an existing output folder with -o."));
                    var source = bin ? DemuxSource.FromBin(identity, await new RpuAnalyzer(tools, runner).AnalyzeAsync(a.Source, token)) :
                        DemuxSource.FromVideo(identity, video!);
                    bool explicitSelection = a.Has("--bl") || a.Has("--el") || a.Has("--rpu") || a.Has("--hdr") || a.Has("--gen");
                    string conv = Choice(a, "--conv", "orig", "orig", "81", "84");
                    var options = new DemuxOptions(
                        Bl: a.Has("--bl") || !explicitSelection && source.CanBl,
                        El: a.Has("--el") || !explicitSelection && source.CanEl,
                        Rpu: a.Has("--rpu") || !explicitSelection && source.CanRpu,
                        Conversion: conv == "81" ? RpuConversion.Hdr10 : conv == "84" ? RpuConversion.Hlg : RpuConversion.Original,
                        Crop: a.Has("--crop"), SaveHdr: a.Has("--hdr") || !explicitSelection && source.Hdr10Plus,
                        Generate: a.Has("--gen"), SkipValidation: a.Has("--skip"), RemoveHdr: a.Has("--nohdr"),
                        Cm29: Choice(a, "--cm", "40", "29", "40") == "29");
                    await new DemuxWorkflow(tools, runner).RunAsync(source, options, a.Output, token: token,
                        onProgress: p => { if (p.Percent is int n) Progress(n); });
                    break;
                }
                case "-remove":
                case "-mkvtomp4":
                {
                    if (video == null) throw new UsageException(T("A video source is required."));
                    var source = new RemoverSource(identity, video);
                    bool mp4 = a.Module == "-mkvtomp4";
                    bool selected = a.Has("--dv") || a.Has("--hdr");
                    var removal = new Removal(!selected || a.Has("--hdr"), !selected || a.Has("--dv"));
                    int audio = mp4 && a.Has("--audio") ? Choice(a, "--audio", "copy", "copy", "eac3", "ac3", "aac") switch
                        { "eac3" => 1, "ac3" => 2, "aac" => 3, _ => 0 } : 0;
                    await new RemoverWorkflow(tools, runner).RunAsync(source, removal, a.Output!, false, _ => { },
                        p => { if (p.Percent is int n) Progress(n); }, token, mp4 ? new Mp4OptionsData(audio, a.Has("--fakep5") || a.Has("--fakep8"), a.Has("--p7-dual-track")) : null);
                    break;
                }
                case "-inject":
                case "-hybrid":
                {
                    if (video == null) throw new UsageException(T("A video source is required."));
                    using var temp = TempArtifactRegistry.BeginOperation();
                    string? input = a.Get("-i"), rpu = null, hdr = null, el = null, xml = null, generation = null;
                    if (input != null && !File.Exists(input)) throw new UsageException(T("Source file not found: {0}", input));
                    if (a.Module == "-inject")
                    {
                        if (input != null)
                            switch (Path.GetExtension(input).ToLowerInvariant())
                            {
                                case ".bin": rpu = input; break;
                                case ".xml": xml = input; break;
                                case ".hevc": case ".h265": el = input; break;
                                case ".json": hdr = input; break;
                                default: throw new UsageException(T("Unsupported metadata file: {0}", input));
                            }
                        hdr = a.Get("--hdr") ?? hdr; el = a.Get("--el") ?? el;
                        if (hdr != null && !File.Exists(hdr)) throw new UsageException(T("Source file not found: {0}", hdr));
                        if (el != null && !File.Exists(el)) throw new UsageException(T("Source file not found: {0}", el));
                        if (input == null && hdr == null && el == null && !a.Has("--nodv") && !a.Has("--nohdr") &&
                            !a.Has("--area") && !a.Has("--delay") && !a.Has("--custom"))
                            throw new UsageException(T("Injector requires metadata or an editing option."));
                        if (a.Get("--cm") != null && hdr != null && rpu == null && xml == null && el == null)
                            generation = hdr;
                    }
                    else
                    {
                        VideoAnalysisResult? donor = input == null ? null : await new VideoAnalyzer(tools, runner, "CLI").AnalyzeAsync(input, token, analyzeActiveArea: false);
                        string dv = Choice(a, "--dv", donor?.HasDolbyVision == true ? "meta" :
                            video.DetectedFormat.Contains("HDR10+") && !video.HasDolbyVision ? "hdr" : "keep", "keep", "meta", "hdr", "mhdr", "off");
                        string hm = Choice(a, "--hdr", donor?.DetectedFormat.Contains("HDR10+") == true ? "meta" : "keep", "keep", "meta", "off");
                        if ((dv == "meta" || dv == "mhdr" || hm == "meta") && input == null)
                            throw new UsageException(T("This option requires a metadata video supplied with -i."));
                        if (dv == "meta")
                        {
                            if (donor?.HasDolbyVision != true) throw new UsageException(T("The metadata video has no Dolby Vision RPU."));
                            rpu = Path.Combine(temp.DirectoryPath, "donor.bin");
                            await new RpuExtractor(tools, runner).ExtractFromContainerAsync(input!, donor.StreamLayout is { IsDualLayer: true } l ? l.EnhancementLayerIndex : null,
                                rpu, 2, cancellationToken: token, singleVideo: donor.VideoCount == "1");
                        }
                        async Task<string> ExtractHdr(string path, string name)
                        {
                            string target = Path.Combine(temp.DirectoryPath, name);
                            await new Hdr10PlusStreamExtractor(tools, runner).ExtractAsync(path, null, target, token);
                            if (!(await Hdr10PlusJsonValidator.AnalyzeAsync(target, token)).IsValid)
                                throw new UsageException(T("The file could not be recognized as HDR10+ JSON."));
                            return target;
                        }
                        if (hm == "meta" || dv == "mhdr") hdr = await ExtractHdr(input!, "donor.json");
                        if (hm == "keep") hdr = null;
                        if (dv == "hdr") generation = await ExtractHdr(a.Source, "source.json");
                        if (dv == "mhdr") generation = hdr;
                        bool removeHdr = hm != "keep" && video.DetectedFormat.Contains("HDR10+");
                        var req = new InjectorRequest(a.Source, a.Output!, rpu, hm == "meta" ? hdr : null, Area(a, video), delay,
                            RemoveHdr10Plus: removeHdr, DvProfile: dv is "meta" or "hdr" or "mhdr" ? 8 : null,
                            TargetFps: fps, L6Mode: l6, FixSceneCuts: !a.Has("--no-scfix"), MuxContainer: !a.Has("--raw"),
                            HdrToDvConfig: generation == null ? null : DemuxWorkflow.GenerationConfig(video, Choice(a, "--cm", "40", "29", "40") == "29"),
                            VideoAnalysis: video, RemoveDv: video.HasDolbyVision && dv != "keep", PreserveSource: true,
                            RpuDelay: dv == "hdr" ? 0 : delay, GenerationJson: generation);
                        await new InjectorWorkflow(tools, runner).RunAsync(req, token);
                        break;
                    }
                    var request = new InjectorRequest(a.Source, a.Output!, rpu, hdr, Area(a, video), delay,
                        EnhancementLayer: el, XmlMetadata: xml, RemoveHdr10Plus: a.Has("--nohdr"),
                        TargetFps: fps, L6Mode: l6, FixSceneCuts: !a.Has("--no-scfix"), CustomJson: a.Get("--custom"),
                        CustomLast: a.Has("--last"), MuxContainer: !a.Has("--raw"),
                        HdrToDvConfig: generation == null ? null : DemuxWorkflow.GenerationConfig(video, Choice(a, "--cm", "40", "29", "40") == "29"),
                        VideoAnalysis: video, RemoveDv: a.Has("--nodv"), GenerationJson: generation);
                    await new InjectorWorkflow(tools, runner).RunAsync(request, token);
                    break;
                }
                case "-generate":
                {
                    if (video == null) throw new UsageException(T("A video source is required."));
                    string type = Choice(a, "--type", "dv", "dv", "hdr10p");
                    bool mux = a.Has("--mux");
                    if (type == "hdr10p")
                    {
                        string[] dvOnly = ["--area", "--crop", "--fps", "--display", "--denoise", "--tune", "--frames", "--l6", "--l9", "--nol2", "--validate-xml", "--trim-template", "--original-rpu", "--scenes", "--xml"];
                        if (dvOnly.Any(a.Has)) throw new UsageException(T("These options require Dolby Vision generation: {0}", string.Join(", ", dvOnly.Where(a.Has))));
                        int Number(string key, int fallback, int min, int max)
                        {
                            if (!a.Has(key)) return fallback;
                            if (!int.TryParse(a.Get(key), out int n) || n < min || n > max)
                                throw new UsageException(T("Invalid value for {0}: {1}. Allowed: {2}", key, a.Get(key) ?? "", $"{min}–{max}"));
                            return n;
                        }
                        int device = Choice(a, "--device", "auto", "auto", "cpu", "cuda") switch { "cpu" => 1, "cuda" => 2, _ => 0 };
                        int metric = Choice(a, "--metric", "hist", "hist", "hybrid") == "hybrid" ? 1 : 0;
                        var settings = new HdrAnalysisOptions(device, metric, Number("--threshold", 3, 0, 200),
                            Number("--minlen", 12, 1, int.MaxValue), !a.Has("--no-crop"), Number("--probes", 7, 0, int.MaxValue),
                            Number("--sample", 1, 1, 8), Number("--scale", 1, 1, 4));
                        await ConsoleGenerator.HdrAsync(a.Source, a.Output!, mux, a.Has("--json"), a.Has("--plot"), settings, tools, runner, token);
                    }
                    else
                    {
                        string[] hdrOnly = ["--device", "--metric", "--threshold", "--minlen", "--probes", "--sample", "--scale", "--no-crop", "--json"];
                        if (hdrOnly.Any(a.Has)) throw new UsageException(T("These options require HDR10+ generation: {0}", string.Join(", ", hdrOnly.Where(a.Has))));
                        int display = a.Has("--display") && int.TryParse(a.Get("--display"), out int id) ? id :
                            a.Has("--display") ? -1 : video.MasteringLuminance.Contains("4000") ? 7 : video.MasteringLuminance.Contains("2000") ? 30 : 20;
                        if (!new[] {20,21,30,31,7,8}.Contains(display)) throw new UsageException(T("Invalid mastering display."));
                        int tune = a.Has("--tune") && int.TryParse(a.Get("--tune"), out int t) ? t : a.Has("--tune") ? 0 : 3;
                        if (tune is < 1 or > 5) throw new UsageException(T("Use --tune with a value from 1 to 5."));
                        string? filter = a.Has("--denoise") ? Choice(a, "--denoise", "1", "1", "2", "3") switch
                        { "1" => "hqdn3d=1.5:1.5:3:3", "2" => "hqdn3d=3:3:6:6", _ => "hqdn3d=6:6:9:9" } : null;
                        await ConsoleGenerator.RunAsync(a.Source, a.Output!, video, mux, a.Has("--xml"), a.Has("--plot"),
                            Area(a, video), a.Has("--crop"), fps, display, filter, a.Has("--frames"), tune,
                            a.Has("--l6"), a.Has("--nol2"), a.Get("--scenes"), tools, runner, token, a.Get("--trim-template"), a.Has("--validate-xml"), a.Get("--original-rpu"), a.Has("--l9"));
                    }
                    break;
                }
                case "-mediainfo":
                {
                    if (video == null) throw new UsageException(T("A video source is required."));
                    SceneCutComparison? scenes = a.Has("--scenecuts") ? await new SceneCutAnalyzer(tools, runner).AnalyzeAsync(a.Source, video, token) : null;
                    if (a.Output != null)
                    {
                        string report = Path.GetExtension(a.Output).Equals(".json", StringComparison.OrdinalIgnoreCase)
                            ? System.Text.Json.JsonSerializer.Serialize(new { Video = video, SceneCuts = scenes },
                                new System.Text.Json.JsonSerializerOptions { WriteIndented = true })
                            : MainWindow.FormatMediaInfoReport(video, a.Source);
                        await File.WriteAllTextAsync(a.Output, report, new UTF8Encoding(false), token);
                    }
                    else if (!a.Has("--activearea") && !a.Has("--scenecuts"))
                        throw new UsageException(T("Use --activearea, --scenecuts or -o for a report."));
                    break;
                }
                default: throw new UsageException(T("This module is not yet available in console mode: {0}", a.Module));
            }
            Progress(100, complete: true);
            if (!Console.IsOutputRedirected) Console.WriteLine();
            return 0;
        }
        catch (OperationCanceledException) { if (!Console.IsOutputRedirected) Console.WriteLine(); Console.Error.WriteLine(T("Operation cancelled.")); return 2; }
        catch (Exception ex)
        {
            if (!Console.IsOutputRedirected) Console.WriteLine();
            Console.Error.WriteLine(T("Error: {0}", ex.Message));
            Console.Error.WriteLine(T("Use --cli /? to view console options."));
            return 1;
        }
    }

    internal static string Help() => T("""
DDVT Toolset — console options
Usage: DDVT-Toolset.exe -i "video.mkv" -module [options] -o "output"

-i FILE               Input video or stream. Required for every input.
--cli                 Start console mode explicitly. -o also starts it.
-inject               Inject metadata into the source video.
  -i FILE             Additional RPU BIN/XML, EL HEVC or HDR10+ JSON.
  --hdr -i FILE       Additional HDR10+ JSON.
  --el -i FILE        Enhancement layer.
  --custom -i FILE    Custom RPU editor JSON. --last applies it last.
  --cm 29|40           CM version for HDR10+ to DV generation.
  --nohdr | --nodv    Remove HDR10+ or Dolby Vision.
-demux                Extract streams and metadata. -o is an existing folder.
  --bl --el --rpu --hdr --gen
  --conv orig|81|84    RPU conversion. --crop clears RPU borders.
  --cm 29|40          CM version for generation. --skip skips HDR validation.
  --nohdr             Remove HDR10+ from the extracted BL.
-remove               Remove DV and HDR10+ by default. --dv or --hdr selects one.
-hybrid               Combine source and metadata video.
  -i FILE             Metadata video.
  --dv keep|meta|hdr|mhdr|off
  --hdr keep|meta|off
  --cm 29|40           CM version for generation.
-mkvtomp4             Convert MKV to MP4.
  --audio copy|eac3|ac3|aac
  --fakep5            Enable Fake Profile 5 signaling for supported Profile 8 sources.
  --p7-dual-track     Save Profile 7 layers in separate video tracks.
-generate             Generate Dolby Vision or HDR10+ metadata.
  --type dv|hdr10p     Generation type (default: dv).
  --mux --plot         Mux into video or export a plot.
  --xml --json         Export additional DV XML or HDR10+ JSON.
  --area auto|L,T,R,B  DV Active Area. --crop crops the mezzanine.
  --fps 23.976|24|25   DV target frame rate.
  --display 20|21|30|31|7|8
  --denoise 1|2|3      DV noise reduction.
  --tune 1|2|3|4|5     DV L1 analysis tuning.
  --frames --l6 --l9 --nol2 --validate-xml
  --trim-template FILE --original-rpu FILE
  --scenes -i FILE      DV scene-cut frame list.
  --device auto|cpu|cuda --metric hist|hybrid
  --threshold N --minlen N --probes N --sample 1..8 --scale 1..4 --no-crop
                       HDR10+ analysis settings.
-mediainfo            Analyze source.
  --playlist PLAYLIST      Select a Blu-ray MPLS playlist (default: longest).
  --activearea --scenecuts
  -o FILE             Write the MediaInfo report as TXT or JSON by extension.
-inject / -hybrid:
  --delay N           Signed frame delay.
  --area keep|auto|L,T,R,B
  --fps keep|23.976|24|25
  --l6 keep|v2r|r2v
  --scfix | --no-scfix
  --raw               Output raw HEVC.
Defaults are used when no optional switches are supplied.
Exit codes: 0 success, 1 error, 2 cancelled.
""");
}
