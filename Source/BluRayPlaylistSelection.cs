using System.Windows;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

internal static class BluRayPlaylistSelection
{
    internal static async Task<bool> SelectStreamAsync(Window owner, string clip, CancellationToken token = default)
    {
        var (_, video) = await App.VideoSession.GetDetachedAsync(
            new VideoAnalyzer(new ToolLocator(), new ProcessRunner()), clip, token);
        if (video.StreamLayout is not { IsDualLayer: false } layout || layout.AllVideoStreams.Count <= 1) return true;
        var picker = new VideoStreamPicker(owner, video, playlist: true);
        if (picker.ShowDialog() != true || picker.SelectedIndex is not int ordinal) return false;
        BluRayPlaylists.SetVideoOrdinal(clip, ordinal);
        return true;
    }
}
