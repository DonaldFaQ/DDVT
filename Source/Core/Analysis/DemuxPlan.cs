namespace DDVT.Toolset.Core.Analysis;

public enum RpuConversion { Original, Hdr10, Hlg }
public enum DemuxStep { Layers, Bl, El, Rpu, Hdr10Plus, Generate, Xml, Json, Save }
public enum DemuxError { Format, Layout, Metadata, InvalidRpu, Options, Changed, Conflict, Tool, Output, Timestamps }
public sealed class DemuxException(DemuxError reason, string detail = "") : Exception($"{reason} {detail}")
{
    public DemuxError Reason => reason;
    public string Detail => detail;
}

public sealed record DemuxSource(MediaFileIdentity File, VideoAnalysisResult? Video, RpuAnalysis? Bin,
    int Profile, bool Hdr10Plus)
{
    public bool Dual => Video?.StreamLayout?.IsDualLayer == true;
    public bool CanBl => Video is { IsEnhancementLayer: false } && Profile != 5;
    public bool CanEl => CanBl && Profile == 7;
    public bool CanRpu => Video != null && Profile is 5 or 7 or 8;
    public RpuConversion DefaultConversion => CanRpu && (Profile != 8 || Video!.DetectedFormat.Contains("HLG"))
        ? RpuConversion.Hdr10 : RpuConversion.Original;

    public static DemuxSource FromVideo(MediaFileIdentity file, VideoAnalysisResult video)
    {
        if (!video.Codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase))
            throw new DemuxException(DemuxError.Format);
        int.TryParse(video.RpuProfile, out int profile);
        if (video.VideoCount != "1" && (video.StreamLayout?.IsDualLayer != true || profile != 7))
            throw new DemuxException(DemuxError.Layout);
        bool hdr = video.DetectedFormat.Contains("HDR10+") && profile != 5 && !video.IsEnhancementLayer;
        if (profile is not (5 or 7 or 8) && (!hdr || profile != 0 || video.DetectedFormat.Contains("Dolby Vision")))
            throw new DemuxException(DemuxError.Metadata);
        return new(file, video, null, profile, hdr);
    }

    public static DemuxSource FromBin(MediaFileIdentity file, RpuAnalysis bin)
    {
        if (!int.TryParse(bin.Profile, out int profile) || bin.FrameCount is not > 0)
            throw new DemuxException(DemuxError.InvalidRpu);
        return new(file, null, bin, profile, false);
    }
}

public sealed record DemuxOptions(bool Bl = false, bool El = false, bool Rpu = false,
    RpuConversion Conversion = RpuConversion.Original, bool Crop = false,
    bool SaveHdr = false, bool Generate = false, bool SkipValidation = false,
    bool RemoveHdr = false, bool Cm29 = false)
{
    public bool ExtractHdr => SaveHdr || Generate;
    public int? Mode(int profile) => Conversion switch
    {
        RpuConversion.Hdr10 => profile == 5 ? 3 : 2,
        RpuConversion.Hlg => 4,
        _ => null
    };

    public Dictionary<string, string> Outputs(DemuxSource source)
    {
        var names = new Dictionary<string, string>();
        string stem = Path.GetFileNameWithoutExtension(source.File.FullPath);
        if (source.Bin is { } bin)
        {
            string tag = bin.ElType is null ? $"P{source.Profile}" : $"P{source.Profile} {bin.ElType}";
            names["xml"] = $"{stem}_[{tag}].xml";
            names["json"] = $"{stem}_[{tag}].json";
            return names;
        }
        if ((Bl && !source.CanBl) || (El && !source.CanEl) || (Rpu && !source.CanRpu) ||
            (!Rpu && (Crop || Conversion != RpuConversion.Original)) ||
            ((RemoveHdr || ExtractHdr) && !source.Hdr10Plus) || (RemoveHdr && !Bl) ||
            (SkipValidation && !ExtractHdr) || (Cm29 && !Generate))
            throw new DemuxException(DemuxError.Options);
        if (Bl) names["bl"] = stem + (RemoveHdr ? "_[BL without HDR10+].hevc" : "_[BL].hevc");
        if (El) names["el"] = stem + "_[EL].hevc";
        if (Rpu)
        {
            var tag = Conversion switch
            {
                RpuConversion.Original => $"P{source.Profile}",
                RpuConversion.Hdr10 => "CONVERTED-P8.1",
                RpuConversion.Hlg => "CONVERTED-P8.4",
                _ => throw new DemuxException(DemuxError.Options)
            };
            names["rpu"] = $"{stem}_[RPU_{tag}{(Crop ? "_CROPPED" : "")}].bin";
        }
        if (SaveHdr) names["hdr"] = stem + "_[HDR10+].json";
        if (Generate) names["generated"] = stem + "_[HDR10+ RPU].bin";
        return names;
    }
}
