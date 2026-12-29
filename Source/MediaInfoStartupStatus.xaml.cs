using System.Windows;
using System.Windows.Media;

namespace DDVT.Toolset;

public partial class MediaInfoStartupStatus : Window
{
    public MediaInfoStartupStatus(string path)
    {
        InitializeComponent();
        AdaptiveWindowSizing.InitializeDialog(this);
        SizeToContent = SizeToContent.Manual;
        Width = MinWidth = MaxWidth = 420;
        Height = MinHeight = MaxHeight = 160;
        ResizeMode = ResizeMode.NoResize;
        FileLabel.Text = Path.GetFileName(path);
        void OnProgress(Core.Analysis.AnalysisUpdate update)
        {
            if (update.Finished || update.Kind != Core.Analysis.AnalysisKind.Video ||
                !string.Equals(update.Path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsVisible || _rpuStarted) return;
                AnalysisProgress.IsIndeterminate = update.Progress is null;
                AnalysisProgress.Value = update.Progress ?? 0;
            });
        }
        Core.Analysis.AnalysisActivity.Changed += OnProgress;
        Closed += (_, _) => Core.Analysis.AnalysisActivity.Changed -= OnProgress;
        StatusBadge.Text = "● " + T("Analyzing Video …");
    }



    private bool _rpuStarted;
    public void Report(string status)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsVisible || !status.StartsWith("RPU_", StringComparison.Ordinal)) return;
            _rpuStarted = true;
            bool done = status.EndsWith("|DONE", StringComparison.Ordinal);
            bool failed = status.EndsWith("|FAILED", StringComparison.Ordinal);
            AnalysisProgress.IsIndeterminate = !done && !failed;
            AnalysisProgress.Value = done ? 100 : 0;
            if (done || failed) AnalysisProgress.Visibility = Visibility.Collapsed;
            StatusBadge.Text = "● " + (done ? T("RPU analysis complete.") : failed ? T("RPU sample analysis failed.")
                : status.EndsWith("|EXTRACTED", StringComparison.Ordinal) ? T("FFmpeg: RPU sample extracted.")
                : status.EndsWith("|ANALYZING", StringComparison.Ordinal) ? T("dovi_tool: analyzing RPU sample …")
                : T("Analyzing RPU …"));
        }));
    }
}