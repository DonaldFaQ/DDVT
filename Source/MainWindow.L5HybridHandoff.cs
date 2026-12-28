using DDVT.Toolset.Core.Analysis;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private (string Source, string Donor, ActiveArea Area, int Delay)? _pendingL5HybridHandoff;

    private void SendL5PairToHybrid(string source, string donor, ActiveArea area, int delay)
    {
        _pendingL5HybridHandoff = null;
        ShowModule("Hybrid");
        InputPath.Text = source;
        HybridSource.Text = donor;
        _pendingL5HybridHandoff = (source, donor, area, delay);
        ScheduleHybridAnalysis(sourceChanged: true);
        ScheduleHybridAnalysis(sourceChanged: false);
        ApplyPendingL5HybridHandoff();
    }

    private void ApplyPendingL5HybridHandoff()
    {
        if (_pendingL5HybridHandoff is not { } handoff || _currentModule != "Hybrid" ||
            !string.Equals(InputPath.Text.Trim(), handoff.Source, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(HybridSource.Text.Trim(), handoff.Donor, StringComparison.OrdinalIgnoreCase) ||
            _hybridVideo is null || _hybridDonor is null) return;
        _pendingL5HybridHandoff = null;
        _syncingL5 = true;
        try
        {
            HybridAreaMode.SelectedIndex = 2;
            HybridAreaEnabled.IsChecked = true;
            HybridLeft.Text = handoff.Area.Left.ToString(CultureInfo.InvariantCulture);
            HybridTop.Text = handoff.Area.Top.ToString(CultureInfo.InvariantCulture);
            HybridRight.Text = handoff.Area.Right.ToString(CultureInfo.InvariantCulture);
            HybridBottom.Text = handoff.Area.Bottom.ToString(CultureInfo.InvariantCulture);
            _hybridAreaDefaultKey = HybridAreaConfigurationKey();
            HybridDelay.Text = handoff.Delay.ToString(CultureInfo.InvariantCulture);
            HybridDelayEnabled.IsChecked = handoff.Delay != 0;
            if (_hybridDonor.HasDolbyVision)
            {
                HybridDv.IsChecked = true;
                foreach (ComboBoxItem item in HybridDvMode.Items)
                    if (item.Tag is DvChoice.Import) { HybridDvMode.SelectedItem = item; break; }
                _preferredHybridDv = DvChoice.Import;
            }
            if (_hybridDonor.HasHdr10Plus)
            {
                HybridHdr.IsChecked = true;
                HybridHdrMode.SelectedIndex = 1;
            }
        }
        finally { _syncingL5 = false; }
        StoreL5FromFields();
        UpdateHybridAvailability();
        RefreshManualAreaStyle();
        GlobalStatus.Text = T("Videos and L5 settings sent to Hybrid.");
    }
}
