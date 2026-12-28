using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Tools;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private sealed record HybridPairPlan(
        DvChoice Dv, bool KeepHdr, bool ImportHdr, int L6Mode, ActiveArea? Area,
        long? SceneDelay, bool FixScenes, int Delay, string? Fps, bool Mux,
        List<(string Option, string Reason)> Resets, List<(string Option, string Reason)> Preferences, string? SkipReason);

    private HybridPairPlan PlanHybridPair(VideoAnalysisResult source, VideoAnalysisResult? donor,
        HybridPair? pair, int requestedDelay)
    {
        var resets = new List<(string, string)>();
        var preferences = new List<(string, string)>();
        void Reset(string option, string reason) => resets.Add((option, reason));
        bool sourceHdr = source.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase);
        bool donorHdr = donor?.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase) == true;
        bool sourceDv = source.HasDolbyVision && source.RpuInspection != RpuInspection.Failed;
        bool donorDv = donor?.HasDolbyVision == true && donor.RpuInspection != RpuInspection.Failed;
        var tools = new ToolLocator();
        bool Has(string tool) => tools.Find(tool) is not null;
        bool hdrTools = Has("ffmpeg.exe") && Has("hdr10plus_tool.exe");
        string? skip = null;
        if (IsHybridProfile5(source))
            skip = "Dolby Vision Profile 5 cannot be used as the source base layer";
        else if (!source.Codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase) &&
                 !source.Codec.Contains("H.265", StringComparison.OrdinalIgnoreCase) &&
                 !source.Codec.Contains("H265", StringComparison.OrdinalIgnoreCase))
            skip = "The source video is not HEVC";
        else if (!Has("ffprobe.exe") || !Has("dovi_tool.exe"))
            skip = "FFprobe or dovi_tool is missing";

        bool CanExtract(VideoAnalysisResult? video)
        {
            if (video is null) return false;
            return Path.GetExtension(video.FileName).ToLowerInvariant() switch
            {
                ".mkv" => Has("mkvextract.exe"),
                ".mp4" => Has("mp4box.exe"),
                _ => false
            };
        }
        bool CanUse(DvChoice choice) => choice switch
        {
            DvChoice.Import => donorDv && CanExtract(donor),
            DvChoice.Keep => sourceDv,
            DvChoice.GenerateDonor => donorHdr && hdrTools,
            DvChoice.GenerateSource => sourceHdr && hdrTools,
            _ => true
        };
        var dv = pair?.DvOverride is string dvOverride && Enum.TryParse<DvChoice>(dvOverride, out var selectedDv) ? selectedDv : SelectedDv;
        // An inactive DV option preserves source metadata in Hybrid.
        if (dv == DvChoice.Off && sourceDv) dv = DvChoice.Keep;
        if (donor is not null && ProcessingSettings.PreferHybridBatchSourceDv && !_hybridDvExplicit && pair?.DvOverride is null &&
            sourceDv && donorDv && dv != DvChoice.Off && dv != DvChoice.Keep)
        {
            dv = DvChoice.Keep;
            preferences.Add(("Dolby Vision", "Source video preferred; metadata video Dolby Vision ignored."));
        }
        if (donor is null && sourceHdr && pair?.DvOverride is null)
        {
            if (dv != DvChoice.GenerateSource)
                Reset("Dolby Vision", $"Single HDR10+ pair requires conversion from source HDR10+; using {DvChoice.GenerateSource} instead of {dv}");
            dv = DvChoice.GenerateSource;
            if (!hdrTools) skip ??= "HDR10+ to Dolby Vision conversion tools are unavailable";
        }
        else
        {
            if (pair?.DvOverride is null && dv is DvChoice.GenerateSource or DvChoice.GenerateDonor && (donorDv || sourceDv))
            {
                var direct = donorDv && CanExtract(donor) ? DvChoice.Import : sourceDv ? DvChoice.Keep : dv;
                if (direct != dv)
                {
                    Reset("Dolby Vision", $"Usable Dolby Vision metadata is already present; using {direct} instead of {dv}");
                    dv = direct;
                }
            }
            if (!CanUse(dv))
            {
                var requested = dv;
                dv = new[] { DvChoice.Import, DvChoice.Keep, DvChoice.GenerateDonor, DvChoice.GenerateSource }
                    .FirstOrDefault(CanUse, DvChoice.Off);
                Reset("Dolby Vision", $"Requested {requested} is unavailable; using {dv}");
            }
        }
        bool outputDv = dv != DvChoice.Off;

        bool keepHdr = pair?.HdrOverride is string hdrOverride ? hdrOverride != "Off" : HybridHdr.IsChecked == true;
        bool importHdr = keepHdr && (pair?.HdrOverride is string explicitHdr ? explicitHdr == "Import" : UseDonorHdr);
        if (ProcessingSettings.PreferHybridBatchSourceHdr && !_hybridHdrExplicit && pair?.HdrOverride is null && sourceHdr && donorHdr && importHdr)
        {
            importHdr = false;
            preferences.Add(("HDR10+", "Source video preferred; metadata video HDR10+ ignored."));
        }
        if (keepHdr && (importHdr ? !donorHdr || !hdrTools : !sourceHdr))
        {
            bool requestedImport = importHdr;
            importHdr = donorHdr && hdrTools;
            keepHdr = importHdr || sourceHdr;
            string choice = importHdr ? "import metadata video HDR10+" : keepHdr ? "keep source HDR10+" : "off";
            Reset("HDR10+", $"Requested {(requestedImport ? "metadata video" : "source video")} is unavailable; using {choice}");
        }
        if (sourceHdr && (!keepHdr || importHdr) && !Has("hdr10plus_tool.exe"))
        {
            keepHdr = true;
            importHdr = false;
            Reset("HDR10+", "hdr10plus_tool is missing; keeping source HDR10+");
        }
        int l6 = HybridL6Enabled.IsChecked == true ? HybridL6.SelectedIndex + 1 : 0;
        if (l6 != 0 && (!outputDv || l6 is < 1 or > 2))
        {
            Reset("Level 6 metadata", "The output has no usable Dolby Vision RPU or the mode is invalid");
            l6 = 0;
        }

        ActiveArea? area = pair?.EditedArea;
        if (area is not null && (!outputDv || pair?.AreaFailed == true || !area.IsValid))
        {
            Reset("Active Area", "The output RPU or selected area is unavailable");
            area = null;
        }
        long? sceneDelay = pair?.SceneDelay;
        bool fixScenes = sceneDelay.HasValue && pair?.SceneFailed != true && outputDv;
        if (sceneDelay.HasValue && (!fixScenes || sceneDelay < int.MinValue || sceneDelay > int.MaxValue))
        {
            Reset("Scene cuts", "The output RPU or measured delay is unavailable");
            sceneDelay = null; fixScenes = false;
        }
        else if (pair?.SceneFailed == true)
            Reset("Scene cuts", "Scene-cut analysis failed");

        int delay = fixScenes && sceneDelay.HasValue ? (int)sceneDelay.Value : requestedDelay;
        if (!outputDv && !importHdr && delay != 0)
        {
            Reset("Frame delay", "No metadata stream can receive the delay");
            delay = 0;
        }
        string? fps = HybridFpsEnabled.IsChecked == true ? HybridFps.SelectedIndex switch
        {
            0 => "24000/1001", 1 => "24", 2 => "25", _ => null
        } : null;
        if (HybridFpsEnabled.IsChecked == true && (fps is null || !Has("ffmpeg.exe")))
        {
            Reset("Frame rate", "The selected rate or FFmpeg is unavailable");
            fps = null;
        }
        bool mux = HybridMux.IsChecked == true;
        if (donor is null && dv == DvChoice.GenerateSource && !mux)
        {
            Reset("Output", "Single HDR10+ pair requires muxing the generated Dolby Vision metadata");
            mux = true;
        }
        string ext = Path.GetExtension(source.FileName).ToLowerInvariant();
        string[] required = ext == ".mkv" ? ["mkvmerge.exe", "mkvextract.exe"] :
                            ext == ".mp4" ? ["mp4box.exe"] : [];
        if (required.Length == 0) skip ??= "Unsupported source container";
        foreach (string tool in required)
            if (!Has(tool)) skip ??= tool + " is missing";
        if (dv == DvChoice.Import && donor is not null)
        {
            string donorExt = Path.GetExtension(donor.FileName).ToLowerInvariant();
            if (donorExt == ".mkv" && (!Has("mkvmerge.exe") || !Has("mkvextract.exe")))
                skip ??= "The metadata video requires MKV extraction tools";
            if (donorExt == ".mp4" && !Has("mp4box.exe"))
                skip ??= "The metadata video requires MP4Box";
        }
        if (skip is null && dv is DvChoice.GenerateSource or DvChoice.GenerateDonor && !hdrTools)
            skip = "HDR10+ conversion tools are unavailable";

        return new HybridPairPlan(dv, keepHdr, importHdr, l6, area, sceneDelay, fixScenes, delay, fps, mux, resets, preferences, skip);
    }
}