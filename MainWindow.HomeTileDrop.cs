using DDVT.Toolset.Core.Analysis;
using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private static bool CanDropOnHomeTile(string module, DragEventArgs e, out string path)
    {
        path = "";
        if (module is not ("Hybrid" or "Demuxer" or "Injector" or "Remover" or "MKVtoMP4" or "Generator" or "MediaInfo"))
            return false;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length != 1)
            return false;

        path = paths[0];
        if (Directory.Exists(path)) return module is "Hybrid" or "Remover" or "MKVtoMP4" ||
            (module == "MediaInfo" && BluRayPlaylists.IsSource(path));
        if (!File.Exists(path)) return false;
        if (module == "MediaInfo")
            return Path.GetExtension(path).ToLowerInvariant() is ".iso" or ".bin" or ".json" or ".xml" or ".mkv" or ".mp4" or ".m4v" or ".mov" or ".m2ts" or ".ts" or ".hevc" or ".h265" or ".h264" or ".avc" or ".avi" or ".webm";
        return FileInputRules.IsSource(path, module) && SourceFormatAllowed(module, path);
    }

    private void HomeTile_PreviewDragOver(object sender, DragEventArgs e)
    {
        bool valid = _currentModule == "Home" && _activeOperationCount == 0 &&
            sender is Button { Tag: string module } && CanDropOnHomeTile(module, e, out _);
        e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void HomeTile_PreviewDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_currentModule != "Home" || _activeOperationCount != 0 ||
            sender is not Button { Tag: string module } || !CanDropOnHomeTile(module, e, out string path))
            return;

        NavigateToModule(module, () =>
        {
            if (_currentModule != module) return;
            if (string.Equals(InputPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase))
                QueueSourceValidation(path);
            else
                InputPath.Text = path;
        });
    }
}
