namespace DDVT.Toolset;

public partial class MainWindow
{
    private void UpdateSourceInputHint()
    {
        if (SourceInputHint is null) return;
        SourceInputHint.Text = _currentModule == "MediaInfo"
            ? T("Select or drop a video file, Blu-ray ISO/folder, or metadata file…")
            : T("Select or drop a source video…");
    }

    private void SetFileInputHints()
    {
        UpdateSourceInputHint();
        HybridMetadataHint.Text = T("Select or drop a metadata video…");
        InjectorRpuHint.Text = T("Select or drop Dolby Vision metadata…");
        InjectorHdrHint.Text = T("Select or drop an HDR10+ JSON file…");
        RpuJsonHint.Text = T("Select or drop a custom JSON file…");
        InjectorJsonHint.Text = T("Select or drop a custom JSON file…");
        SceneFileHint.Text = T("Select or drop a scene-cut file…");
    }
}