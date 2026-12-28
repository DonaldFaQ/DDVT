using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool ShowSceneCutPreview()
    {
        if (Environment.GetEnvironmentVariable("DDVT_SCENECUT_PREVIEW") != "1") return false;
        ShowMediaInfo();
        _sceneCutStatusPath = InputPath.Text.Trim();
        _sceneCutSourceKey = L5SourceKey();
        _sceneCutStatusResult = new SceneCutComparison([], [1200, 2400], null, false) {
            OffsetAtStart = 12, OffsetAtEnd = 14,
            MatchedVideoFrames = new Dictionary<long, long?> { [1200] = 1212, [2400] = 2414 }
        };
        Title += " · " + T("Scene-cut simulation");
        SetMediaInfoFooterCompleted(true);
        _analysisFooterFinalized = true;
        RefreshSceneCutStatus();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => {
            var tip = new ToolTip { Content = SceneCutStatusPanel.ToolTip, PlacementTarget = SceneCutStatusPanel,
                Placement = PlacementMode.Top, StaysOpen = true };
            tip.IsOpen = true;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += (_, _) => { timer.Stop(); tip.IsOpen = false; };
            timer.Start();
            Closed += (_, _) => { timer.Stop(); tip.IsOpen = false; };
        }));
        return true;
    }
}
