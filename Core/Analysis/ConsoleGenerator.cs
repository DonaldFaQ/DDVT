using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

// Headless generator uses the same tool sequence and validation as the desktop workflow.
internal static class ConsoleGenerator
{
    internal static async Task RunAsync(string input, string output, VideoAnalysisResult video,
        bool mux, bool exportXml, bool plot, ActiveArea? area, bool crop, string? targetFps,
        int display, string? filter, bool frames, int tuning, bool analyzeL6, bool removeL2,
        string? scenes, ToolLocator tools, ProcessRunner runner, CancellationToken token)
    {
        int[] DisplayIds = [20,21,30,31,7,8];
        if (!DisplayIds.Contains(display)) throw new InvalidDataException(T("Invalid mastering display."));
        if (crop && area == null) throw new InvalidDataException(T("Cropping requires an Active Area."));
        if (scenes != null && !File.Exists(scenes)) throw new FileNotFoundException(T("Source file not found: {0}", scenes));
        string xmlOut = Path.ChangeExtension(output, ".xml"), plotOut = Path.ChangeExtension(output, ".png");
        var targets = new List<string> { output };
        if (exportXml) targets.Add(xmlOut);
        if (plot) targets.Add(plotOut);
        if (targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() != targets.Count ||
            targets.Any(p => File.Exists(p) || Directory.Exists(p) || Path.GetFullPath(p).Equals(Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase)))
            throw new IOException(T("The output already exists: {0}", string.Join(", ", targets)));
        using var temp = TempArtifactRegistry.BeginOperation();
        string mov = Path.Combine(temp.DirectoryPath, "video.mov"), xml = Path.Combine(temp.DirectoryPath, "dv.xml"),
            bin = Path.Combine(temp.DirectoryPath, "rpu.bin"), plotFile = Path.Combine(temp.DirectoryPath, "plot.png");
        async Task Run(string tool, List<string> args)
        {
            var exe = tools.Find(tool) ?? throw new FileNotFoundException(T("Required tool '{0}' was not found in the tools folder.",tool));
            var result = await runner.RunAsync(exe,args,cancellationToken:token);
            if (result.ExitCode != 0) throw new IOException(T("{0} failed (exit code {1}): {2}",tool,result.ExitCode,result.StandardError.Trim()));
        }
            List<string> encode = ["-nostdin","-progress","pipe:1","-v","error","-i",input,"-map","0:v:0","-an","-sn","-dn"];
            var filters = new List<string>();
            if (targetFps is not null) filters.Add($"setpts=N/(({targetFps})*TB)");
            if (crop && area is { } a)
            {
                var dimensions = Regex.Match(video.Resolution, @"(\d+)\s*[×xX]\s*(\d+)");
                if (!dimensions.Success || !int.TryParse(dimensions.Groups[1].Value, out int width) ||
                    !int.TryParse(dimensions.Groups[2].Value, out int height) ||
                    (long)a.Left + a.Right >= width || (long)a.Top + a.Bottom >= height ||
                    (width - a.Left - a.Right) % 2 != 0 || (height - a.Top - a.Bottom) % 2 != 0)
                    throw new InvalidDataException(T("Invalid mezzanine crop dimensions."));
                filters.Add($"crop=iw-{a.Left}-{a.Right}:ih-{a.Top}-{a.Bottom}:{a.Left}:{a.Top}:exact=1");
            }
            if (filter != null) filters.Add(filter);
            if (filters.Count > 0) encode.AddRange(["-vf",string.Join(",", filters)]);
            if (targetFps is not null) encode.AddRange(["-r",targetFps,"-fps_mode","cfr"]);
            else encode.AddRange(["-fps_mode","passthrough"]);
            encode.AddRange(["-strict","experimental","-c:v","prores_ks","-profile:v","3",
                "-vendor","apl0","-qscale:v","4","-pix_fmt","yuv422p10le",mov]);
            var prepared = await CmAnalyzeInput.PrepareAsync(encode, mov, input, targetFps, tools, runner, token);
            long expected = prepared.Frames;
            string rate = prepared.Rate;
            List<string> analyze = ["-m",display.ToString(),"-r",rate,"--source-format",prepared.SourceFormat];
            if (prepared.SupportsTuning) analyze.AddRange(["--analysis-tuning",tuning.ToString(CultureInfo.InvariantCulture)]);
            if (prepared.SaveVersion4) analyze.AddRange(["--save-version","4.0.2"]);
            if (analyzeL6) analyze.Add("--bda");
            if (scenes is not null)
            {
                string shotList = Path.Combine(temp.DirectoryPath, "shots.txt");
                await GeneratorSceneList.WriteAsync(scenes, shotList, expected, token);
                analyze.AddRange(["--shot-list", shotList]);
            }
            else if (frames) analyze.Add("--longplay-analysis");
            if (area != null && !crop) analyze.AddRange(["--letterbox",$"{area.Left}",$"{area.Right}",$"{area.Top}",$"{area.Bottom}"]);
            analyze.AddRange([prepared.Path,xml]);
            await Run("cm_analyze.exe",analyze);
            if (analyzeL6)
            {
                decimal? cll = null, fall = null;
                using (var reader = XmlReader.Create(xml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                {
                    while (reader.Read() && (cll is null || fall is null))
                    {
                        if (reader.NodeType != XmlNodeType.Element) continue;
                        if (reader.LocalName == "MaxCLL" && decimal.TryParse(reader.ReadString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var c)) cll = c;
                        else if (reader.LocalName == "MaxFALL" && decimal.TryParse(reader.ReadString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) fall = f;
                    }
                }
                if (cll is null || fall is null) throw new InvalidDataException(T("Could not read RPU Level 6 metadata."));
                string l6Xml = Path.Combine(temp.DirectoryPath, "level6.xml");
                await Run("metafier.exe", ["-o",l6Xml,"--max-fall-cll",
                    decimal.Floor(fall.Value).ToString(CultureInfo.InvariantCulture),
                    decimal.Floor(cll.Value).ToString(CultureInfo.InvariantCulture),xml]);
                xml = l6Xml;
            }
            if (removeL2)
            {
                string editedXml = Path.Combine(temp.DirectoryPath, "without-l2.xml");
                await GeneratorXmlEdits.RemoveL2TrimsAsync(xml, editedXml, display % 2 == 0 ? [27,48] : [28,49], token);
                xml = editedXml;
            }
            var size = Regex.Match(video.Resolution,@"(\d+)\s*×\s*(\d+)");
            await Run("dovi_tool.exe",["generate","--xml",xml,"--canvas-width",size.Groups[1].Value,"--canvas-height",size.Groups[2].Value,"-o",bin]);
            var metadata = await new RpuAnalyzer(tools, runner).AnalyzeAsync(bin, token, trackActivity: false);
            (double Max, double Min, double Cll, double Fall)? level6 = null;
            if (!analyzeL6)
            {
                var light = Regex.Match(metadata.L1ContentLightLevel ?? "",
                    @"MaxCLL:\s*(\d+(?:\.\d+)?)\s*nits,\s*MaxFALL:\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                if (!light.Success || !double.TryParse(light.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double cll) ||
                    !double.TryParse(light.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double fall))
                    throw new InvalidDataException(T("Could not read RPU Level 6 metadata."));
                int[] maxNits = [1000,1000,2000,2000,4000,4000];
                int[] minUnits = [1,1,5,5,50,50];
                int displayIndex = Array.IndexOf(DisplayIds, display);
                level6 = (maxNits[displayIndex], minUnits[displayIndex], Math.Floor(cll), Math.Floor(fall));
            }
            string edited = Path.Combine(temp.DirectoryPath, "combined-edits.bin");
            await new RpuEditor(tools, runner).ApplyChangesAsync(bin, edited, crop ? area : null,
                level6: level6, fixSceneCuts: true, cancellationToken: token);
            File.Move(edited, bin, true);
            metadata = await new RpuAnalyzer(tools, runner).AnalyzeAsync(bin, token, trackActivity: false);
            if (metadata.FrameCount is null or <= 0) throw new InvalidDataException(T("The RPU file is empty."));
            // Container frame-count tags can be stale. The MOV contains the exact
            // frames sent to CM Analyze, including any explicitly selected filter.
            if (metadata.FrameCount != expected)
                throw new InvalidDataException(T("The generated RPU frame count differs from the video."));
            string l8Config = Path.Combine(temp.DirectoryPath, "level8.json");
            string l8Rpu = Path.Combine(temp.DirectoryPath, "level8.bin");
            string l8Edit = Path.Combine(temp.DirectoryPath, "level8-edit.json");
            string finalRpu = Path.Combine(temp.DirectoryPath, "final.bin");
            var l8 = new
            {
                cm_version = "V40", length = expected,
                default_metadata_blocks = new object[]
                {
                    new { Level2 = new { target_max_pq = 2081 } },
                    new { Level2 = new { target_max_pq = 2851 } },
                    new { Level2 = new { target_max_pq = 3079 } },
                    new { Level3 = new { } },
                    new { Level8 = new { target_display_index = 1 } }
                }
            };
            await File.WriteAllTextAsync(l8Config, JsonSerializer.Serialize(l8), token);
            await Run("dovi_tool.exe", ["generate","-j",l8Config,"-o",l8Rpu]);
            await File.WriteAllTextAsync(l8Edit, JsonSerializer.Serialize(new { source_rpu = l8Rpu, rpu_levels = new[] { 8 }, allow_cmv4_transfer = true }), token);
            await Run("dovi_tool.exe", ["editor","-i",bin,"-j",l8Edit,"-o",finalRpu]);
            File.Move(finalRpu, bin, true);

        if (plot) await new MediaInfoOperations(tools, runner).CreateDolbyVisionPlotAsync(input, plotFile, token, bin, Path.GetFileName(output));
        if (mux)
        {
            var request = new InjectorRequest(input, output, bin, null, null, 0,
                TargetFps: targetFps, FixSceneCuts: false, MuxContainer: true, VideoAnalysis: video,
                RemoveDv: video.HasDolbyVision, PreserveSource: true);
            await new InjectorWorkflow(tools, runner).RunAsync(request, token);
        }
        foreach (var target in targets.Where(p => !mux || p != output))
        {
            token.ThrowIfCancellationRequested();
            string from = target == xmlOut && exportXml ? xml : target == plotOut && plot ? plotFile : bin;
            string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.Copy(from, staged); File.Move(staged, target); }
            finally { if (File.Exists(staged)) File.Delete(staged); }
        }
    }

    internal static async Task HdrAsync(string input, string output, bool mux, bool json, bool plot,
        HdrAnalysisOptions options, ToolLocator tools, ProcessRunner runner, CancellationToken token)
    {
        string jsonOut = Path.ChangeExtension(output, ".json"), plotOut = Path.ChangeExtension(output, ".png");
        var targets = new List<string> { output };
        if (mux && json) targets.Add(jsonOut);
        if (plot) targets.Add(plotOut);
        if (targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() != targets.Count ||
            targets.Any(p => File.Exists(p) || Directory.Exists(p) || Path.GetFullPath(p).Equals(Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase)))
            throw new IOException(T("The output already exists: {0}", string.Join(", ", targets)));
        using var temp = TempArtifactRegistry.BeginOperation();
        string staged = Path.Combine(temp.DirectoryPath, "hdr10plus.json"), plotFile = Path.Combine(temp.DirectoryPath, "plot.png");
        await Hdr10PlusLabGenerator.GenerateAsync(input, staged, temp.DirectoryPath, tools, runner, token, options);
        if (plot) await new MediaInfoOperations(tools, runner).CreateHdr10PlusPlotAsync(input, plotFile, token, generatedJson: staged);
        if (mux) await new InjectorWorkflow(tools, runner).RunAsync(
            new InjectorRequest(input, output, null, staged, null, 0, FixSceneCuts: false, MuxContainer: true, PreserveSource: true), token);
        foreach (var target in targets.Where(p => !mux || p != output))
        {
            token.ThrowIfCancellationRequested();
            string from = plot && target == plotOut ? plotFile : staged;
            string copy = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.Copy(from, copy); File.Move(copy, target); }
            finally { if (File.Exists(copy)) File.Delete(copy); }
        }
    }
}
