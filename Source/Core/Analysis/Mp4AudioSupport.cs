namespace DDVT.Toolset.Core.Analysis;

public static class Mp4AudioSupport
{
    // Audio formats handled by the FFmpeg MP4 muxer used by MKVtoMP4.
    public static bool CanCopy(MediaTrackInfo track)
    {
        string format = track.Fields.GetValueOrDefault("Format")?.Trim() ?? "";
        return format.ToUpperInvariant() is "AAC" or "AC-3" or "E-AC-3" or "DTS" or "TRUEHD" or "DOLBY TRUEHD" or "MLP FBA" or "MLP" or
                "FLAC" or "OPUS" or "ALAC" or "MPEG AUDIO" or "MP3" or "MP2" or "VORBIS" or "PCM" or "MPEG-H 3D AUDIO";
    }

    public static string Name(MediaTrackInfo track) =>
        track.Fields.GetValueOrDefault("Format") ?? track.Fields.GetValueOrDefault("CodecID") ?? "Unknown";
}
