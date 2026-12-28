namespace DDVT.Toolset.Core.Analysis;

public static class Mp4VideoSupport
{
    public static bool CanCopy(VideoAnalysisResult video) => video.VideoTracks.Count > 0 && video.VideoTracks.All(track =>
        (track.Fields.GetValueOrDefault("Format") ?? "").Trim().ToUpperInvariant() is
            "AVC" or "HEVC" or "AV1" or "VP9" or "MPEG-4 VISUAL" or "MPEG VIDEO" or "VC-1" or
            "JPEG" or "JPEG 2000" or "PNG" or "FFV1" or "VVC" or "EVC" or "APV");

    public static string Name(VideoAnalysisResult video) =>
        video.VideoTracks.FirstOrDefault()?.Fields.GetValueOrDefault("Format") ?? video.Codec;
}
