using DDVT.Toolset.Core.Analysis;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private static ActiveArea? ReadManualActiveArea(TextBox left, TextBox top, TextBox right, TextBox bottom)
    {
        static bool Read(TextBox box, out int value) =>
            int.TryParse(box.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        return Read(left, out int l) && Read(top, out int t) && Read(right, out int r) && Read(bottom, out int b)
            ? new ActiveArea(l, t, r, b) : null;
    }

    private bool _letterboxBadgeActive;
    private string? _hybridManualAreaSource;

    private void ManualAreaFieldChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized) return;
        StoreL5FromFields();
        if (sender is TextBox box && box.Name.StartsWith("Hybrid", StringComparison.Ordinal))
            UpdateHybridAvailability();
        RefreshManualAreaStyle();
    }

    private void ManualAreaOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) RefreshManualAreaStyle();
        if (IsInitialized && !_syncingL5 && _currentModule == "Injector" && InjectorUseArea.IsChecked == true && InjectorAreaMode.SelectedIndex == 0 && _injectorVideo is { DetectedAreaValues: null })
            ScheduleInjectorAnalysis();
    }

    private void SetHybridDetectedManualArea(ActiveArea area)
    {
        string source = InputPath.Text.Trim();
        if (!string.Equals(source, _hybridManualAreaSource, StringComparison.OrdinalIgnoreCase))
        {
            area = GetEditedL5Area() ?? area;
            _syncingL5 = true;
            try
            {
            HybridLeft.Text = area.Left.ToString(CultureInfo.InvariantCulture);
            HybridTop.Text = area.Top.ToString(CultureInfo.InvariantCulture);
            HybridRight.Text = area.Right.ToString(CultureInfo.InvariantCulture);
            HybridBottom.Text = area.Bottom.ToString(CultureInfo.InvariantCulture);
            _hybridManualAreaSource = source;
            }
            finally { _syncingL5 = false; }
        }
        RefreshManualAreaStyle();
    }

    private ActiveArea? _labelVideoArea, _labelRpuArea;

    private void SetAreaPixelLabels(ActiveArea video, ActiveArea? rpu)
    {
        _labelVideoArea = video;
        _labelRpuArea = rpu;
        void Label(TextBlock label, string key, int measured, int? target)
        {
            label.Inlines.Clear();
            label.Text = T(key, target ?? measured);
            label.SetResourceReference(TextBlock.ForegroundProperty, target is null || target == measured ? "SuccessText" : "WarningText");
            label.ToolTip = null;
        }
        Label(ActiveAreaTopLabel, "Top: {0} px", video.Top, rpu?.Top);
        Label(ActiveAreaBottomLabel, "Bottom: {0} px", video.Bottom, rpu?.Bottom);
        Label(ActiveAreaLeftLabel, "Left: {0} px", video.Left, rpu?.Left);
        Label(ActiveAreaRightLabel, "Right: {0} px", video.Right, rpu?.Right);
    }
    private bool UsesDetectedActiveArea() =>
        (_currentModule == "Injector" && InjectorUseArea?.IsChecked == true && InjectorAreaMode?.SelectedIndex == 0) ||
        (_currentModule == "Hybrid" && HybridAreaEnabled?.IsChecked == true && HybridAreaMode?.SelectedIndex == 0);

    private ActiveArea? DisplayedRpuArea(ActiveArea? original, ActiveArea? detected) =>
        UsesDetectedActiveArea() && detected is not null ? detected :
        ((_currentModule == "Hybrid" && HybridAreaEnabled.IsChecked == true && HybridAreaMode.SelectedIndex == 2) ||
         (_currentModule == "Injector" && InjectorUseArea.IsChecked == true && InjectorAreaMode.SelectedIndex == 2))
            ? GetEditedL5Area() ?? original : original;

    private void RefreshSelectedActiveAreaBadge()
    {
        if (_currentModule == "Injector" && InjectorRpuAreaSummary?.Visibility == Visibility.Visible &&
            _injectorVideo?.RpuActiveAreaValues is { } injectorRpu)
        {
            var detected = _injectorVideo.DetectedAreaValues;
            DetectedValueBadges.RenderActiveArea(InjectorRpuAreaSummary, DisplayedRpuArea(injectorRpu, detected)!, true, detected);
            LinkInjectorAreaBadge(InjectorRpuAreaSummary);
            UpdateMkvToMp4SourceFrame();
        }
        else if (_currentModule == "Hybrid" && HybridRpuAreaSummary?.Visibility == Visibility.Visible &&
            _hybridDonor?.RpuActiveAreaValues is { } hybridRpu)
        {
            var detected = _hybridVideo?.DetectedAreaValues;
            RenderHybridRpuArea(hybridRpu, detected);
            UpdateMkvToMp4SourceFrame();
        }
    }
    private void RefreshManualAreaStyle()
    {
        if (AreaLeft is null || AreaTop is null || AreaRight is null || AreaBottom is null ||
            HybridLeft is null || HybridTop is null || HybridRight is null || HybridBottom is null) return;

        RefreshSelectedActiveAreaBadge();
        InjectorAreaWarning.Visibility = Visibility.Collapsed;

        static (bool Mismatch, ActiveArea? Area) Paint(TextBox[] fields, ActiveArea? reference)
        {
            int?[] expected = reference is null ? [null, null, null, null]
                : [reference.Left, reference.Top, reference.Right, reference.Bottom];
            int?[] entered = new int?[4];
            bool mismatch = false;
            for (int i = 0; i < fields.Length; i++)
            {
                bool valid = int.TryParse(fields[i].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 0;
                if (valid) entered[i] = value;
                bool wrong = valid && expected[i].HasValue && value != expected[i]!.Value;
                mismatch |= wrong;
                fields[i].SetResourceReference(TextBox.ForegroundProperty, !valid ? "TextMuted" : wrong ? "WarningText" : reference is null ? "TextMuted" : "SuccessText");
            }
return (mismatch, entered.All(v => v.HasValue)
                ? new ActiveArea(entered[0]!.Value, entered[1]!.Value, entered[2]!.Value, entered[3]!.Value) : null);
        }

        var injector = Paint(new[] { AreaLeft, AreaTop, AreaRight, AreaBottom },
            _injectorVideo?.HasMultipleActiveAreas == true ? ActiveArea.Zero : _injectorVideo?.DetectedAreaValues);
        var hybrid = Paint(new[] { HybridLeft, HybridTop, HybridRight, HybridBottom },
            _hybridVideo?.HasMultipleActiveAreas == true ? ActiveArea.Zero : _hybridVideo?.DetectedAreaValues);

        var empty = (Mismatch: false, Area: (ActiveArea?)null);
        var current = _currentModule == "Injector"
            ? (Video: _injectorVideo, State: InjectorAreaMode?.SelectedIndex == 2 && InjectorUseArea?.IsChecked == true ? injector : empty)
            : _currentModule == "Hybrid"
                ? (Video: _hybridVideo, State: HybridAreaEnabled?.IsChecked == true && HybridAreaMode?.SelectedIndex == 2 ? hybrid : empty)
                : (Video: (VideoAnalysisResult?)null, State: empty);
        if (current.Video?.DetectedAreaValues is not { } detected || _activeOperationCount > 0) return;

        bool manualActive = (_currentModule == "Injector" && InjectorAreaMode?.SelectedIndex == 2 && InjectorUseArea?.IsChecked == true)
            || (_currentModule == "Hybrid" && HybridAreaEnabled?.IsChecked == true && HybridAreaMode?.SelectedIndex == 2);
        // The graphic always shows measured video values. Manual inputs affect only the warning and colors.
        UpdateActiveAreaVisual(manualActive
            ? current.Video with { RpuActiveAreaValues = detected, AllSamplesDifferFromRpu = false }
            : current.Video, false);
        if (manualActive)
        {
            // The editor describes the target RPU borders. Keep the measured
            // video borders intact and redraw the overlay on every valid edit.
            RpuAreaOverlayVisual.SetAreas(current.Video.Resolution, detected, current.State.Area);
            if (current.State.Area is not null)
            {
            }
        }
        SetInputWarning(InjectorManualWarning, null);
        SetInputWarning(HybridManualWarning, null);
        if (manualActive)
        {
            SetAreaPixelLabels(current.Video.HasMultipleActiveAreas ? ActiveArea.Zero : detected, current.State.Area);
            ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
            ActiveAreaMismatchNotice.Text = string.Empty;
            if (current.State.Area is not null && current.State.Mismatch)
                SetActiveAreaStatusBadge(T("⚠ Manual Active Area differs from the reference values."), yellow: true);
        }
        if (!current.State.Item1 || current.State.Area is null) return;
        var orange = (Brush)FindResource("WarningText");
        var shade = DdvtPalette.Get("LetterboxMatte");
        ActiveAreaVisualBorder.BorderBrush = StatusFooterBorder.BorderBrush;
        ActiveAreaVisualBorder.SetResourceReference(Border.BackgroundProperty, "WarningBackground");
        ActiveAreaTopShade.Background = ActiveAreaBottomShade.Background = ActiveAreaLeftShade.Background = ActiveAreaRightShade.Background = shade;
        ActiveAreaMismatchNotice.Text = T("⚠ Manual Active Area differs from the reference values.");
        ActiveAreaMismatchNotice.Foreground = orange;
        ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        CompletedLetterboxPanel.Visibility = CanShowLetterbox ? Visibility.Visible : Visibility.Collapsed;
    }
}

