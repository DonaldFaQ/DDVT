using DDVT.Toolset.Core.Analysis;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private string? _injectorAreaDefaultKey, _hybridAreaDefaultKey;

    private bool IsImaxZeroTarget(VideoAnalysisResult video)
    {
        if (!video.HasMultipleActiveAreas) return false;
        ActiveArea? target = _currentModule switch
        {
            "Injector" when InjectorUseArea.IsChecked == true && InjectorAreaMode.SelectedIndex == 2 =>
                ReadManualActiveArea(AreaLeft, AreaTop, AreaRight, AreaBottom),
            "Hybrid" when HybridAreaEnabled.IsChecked == true && HybridAreaMode.SelectedIndex == 2 =>
                ReadManualActiveArea(HybridLeft, HybridTop, HybridRight, HybridBottom),
            "Generator" when GenArea.IsChecked == true && GenAreaMode.SelectedIndex == 1 =>
                ReadManualActiveArea(GenLeft, GenTop, GenRight, GenBottom),
            "Injector" when InjectorUseArea.IsChecked != true => video.RpuActiveAreaValues,
            "Hybrid" when HybridAreaEnabled.IsChecked != true => HybridRpuReference(),
            "Generator" when GenArea.IsChecked != true => ActiveArea.Zero,
            _ => null
        };
        return ActiveArea.Zero.Matches(target);
    }

    private static void ApplyAreaDefaults(ActiveArea? video, ActiveArea? rpu,
        ToggleButton toggle, ComboBox mode, TextBox[] fields, bool imax = false)
    {
        if (!DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders)
        {
            toggle.IsChecked = false;
            mode.SelectedIndex = 1;
            var original = rpu ?? ActiveArea.Zero;
            int[] originalOffsets = [original.Left, original.Top, original.Right, original.Bottom];
            for (int i = 0; i < fields.Length; i++)
                fields[i].Text = originalOffsets[i].ToString(CultureInfo.InvariantCulture);
            return;
        }
        if (imax)
        {
            toggle.IsChecked = !ActiveArea.Zero.Matches(rpu);
            mode.SelectedIndex = 2;
            foreach (var field in fields) field.Text = "0";
            return;
        }
        bool matches = video is not null && video.Matches(rpu);
        toggle.IsChecked = !matches;
        bool hasVideoBorders = video is not null && !video.Matches(ActiveArea.Zero);
        mode.SelectedIndex = hasVideoBorders ? 0 : 2;
        var values = video ?? ActiveArea.Zero;
        int[] offsets = [values.Left, values.Top, values.Right, values.Bottom];
        for (int i = 0; i < fields.Length; i++)
            fields[i].Text = offsets[i].ToString(CultureInfo.InvariantCulture);
    }

    private void DiscardStaleAutomaticArea(ActiveArea? video, ActiveArea? rpu)
    {
        if (!DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders || video is null ||
            video.Matches(rpu) || L5SourceKey() is not string key) return;
        // A previous L5 target must not override a newly detected automatic target.
        _l5Edits.Remove(key);
    }

    private void ApplyInjectorAreaDefaults(string key, ActiveArea? video, ActiveArea? rpu, bool imax)
    {
        if (DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders && video is null) return;
        key += "|" + video?.ToLegacyValueString() + "|" + rpu?.ToLegacyValueString() + "|" + imax;
        if (_injectorAreaDefaultKey == key) return;
        _injectorAreaDefaultKey = key;
        if (_currentModule == "Injector") DiscardStaleAutomaticArea(video, rpu);
        _syncingL5 = true;
        try { ApplyAreaDefaults(video, rpu, InjectorUseArea, InjectorAreaMode, [AreaLeft, AreaTop, AreaRight, AreaBottom], imax); }
        finally { _syncingL5 = false; }
        if (_currentModule == "Injector" && !DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders) ApplyStoredL5();
        UpdateInjectorInputModeVisibility();
        RefreshManualAreaStyle();
    }

    private string HybridAreaDefaultKey() => InputPath.Text.Trim() + "|" + HybridSource.Text.Trim() + "|" + SelectedDv;

    private string HybridAreaConfigurationKey() => HybridAreaDefaultKey() + "|" +
        _hybridVideo?.DetectedAreaValues?.ToLegacyValueString() + "|" +
        HybridRpuReference()?.ToLegacyValueString() + "|" + _hybridVideo?.HasMultipleActiveAreas;

    private void HybridAreaUserClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (!_syncingL5) _hybridAreaDefaultKey = HybridAreaConfigurationKey();
    }

    private void ApplyHybridAreaDefaults()
    {
        if (_hybridVideo is null) return;
        if (DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders && _hybridVideo.DetectedAreaValues is null) return;
        string key = HybridAreaConfigurationKey();
        if (_hybridAreaDefaultKey == key) return;
        _hybridAreaDefaultKey = key;
        if (_currentModule == "Hybrid") DiscardStaleAutomaticArea(_hybridVideo.DetectedAreaValues, HybridRpuReference());
        _syncingL5 = true;
        try { ApplyAreaDefaults(_hybridVideo.DetectedAreaValues, HybridRpuReference(),
            HybridAreaEnabled, HybridAreaMode, [HybridLeft, HybridTop, HybridRight, HybridBottom], _hybridVideo.HasMultipleActiveAreas); }
        finally { _syncingL5 = false; }
        if (_currentModule == "Hybrid" && !DDVT.Toolset.Core.Settings.ProcessingSettings.AutoConfigureBorders) ApplyStoredL5();
        UpdateHybridAvailability();
        RefreshManualAreaStyle();
    }
}
