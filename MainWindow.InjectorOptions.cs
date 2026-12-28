using Microsoft.Win32;
using DDVT.Toolset.Core.Analysis;
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void InjectorGenerateDv_Changed(object sender, RoutedEventArgs e)
    {
        if (IsInitialized && _currentModule == "Injector") { UpdateInjectorOptionGroups(); UpdateInjectorOutputPath(); }
    }

    private void InjectorMux_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _currentModule != "Injector") return;
        _outputPathUserEdited = false;
        UpdateInjectorOutputPath();
    }

    private void InjectorAdvanced_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    { if (IsInitialized) UpdateInjectorStartAvailability(); }

    private string? _manualAreaSource;

    private void SetInjectorManualArea(ActiveArea area)
    {
        if (_syncingL5) return;
        _syncingL5 = true;
        try
        {
        AreaLeft.Text = area.Left.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AreaTop.Text = area.Top.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AreaRight.Text = area.Right.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AreaBottom.Text = area.Bottom.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _manualAreaSource = InputPath.Text.Trim();
        }
        finally { _syncingL5 = false; }
        RefreshManualAreaStyle();
    }

    private void InjectorAreaMode_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (InjectorManualArea is null || InjectorAreaMode is null) return;
        if (_syncingL5) return;
        InjectorManualArea.Visibility = InjectorAreaMode.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (IsInitialized) RefreshManualAreaStyle();
        if (IsInitialized && _currentModule == "Injector" && InjectorUseArea.IsChecked == true && InjectorAreaMode.SelectedIndex == 0 && _injectorVideo is { DetectedAreaValues: null }) ScheduleInjectorAnalysis();
        if (IsInitialized && InjectorAreaMode.SelectedIndex == 2 && _injectorVideo?.DetectedAreaValues is { } area)
            SetInjectorManualArea(GetEditedL5Area() ?? area);
    }

    private ActiveArea? GetInjectorArea(ActiveArea? detected)
    {
        if (InjectorUseArea.IsChecked != true || InjectorAreaMode.SelectedIndex == 1) return null;
        if (InjectorAreaMode.SelectedIndex != 2) return detected;
        return ReadManualActiveArea(AreaLeft, AreaTop, AreaRight, AreaBottom);
    }

    private void InjectorCustomEnabled_Changed(object sender, RoutedEventArgs e)
    { if (IsInitialized) UpdateInjectorStartAvailability(); }

    private string _injectorCustomJsonPath = string.Empty;
    private bool HasValidCustomJson()
    {
        if (!FileInputRules.IsJson(_injectorCustomJsonPath)) return false;
        try
        {
            using var stream = System.IO.File.OpenRead(_injectorCustomJsonPath);
            using var json = System.Text.Json.JsonDocument.Parse(stream);
            return json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException) { return false; }
    }

    private void InjectorCustomJson_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!IsInitialized || InjectorCustomJson.Text.Length != 0) return;
        _injectorCustomJsonPath = string.Empty;
        InjectorCustomJson.ToolTip = T("Select or drop a custom dovi_tool JSON file. Its RPU edits are applied during processing.");
        UpdateInjectorStartAvailability();
    }

    private void InjectorCustomBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (_sourceChangesLocked) return;
        var dialog = new OpenFileDialog { Title = T("Select custom RPU edit JSON"), Filter = T("JSON files") + "|" + FileInputRules.JsonPattern, CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
        {
            _injectorCustomJsonPath = dialog.FileName;
            InjectorCustomJson.Text = System.IO.Path.GetFileName(dialog.FileName);
            InjectorCustomJson.ToolTip = T("Select or drop a custom dovi_tool JSON file. Its RPU edits are applied during processing.");
            ValidateInjectorCustomJson();
        }
    }
    private void InjectorCustomJson_Drop(object sender, DragEventArgs e)
    {
        if (_sourceChangesLocked) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0 ||
            !File.Exists(files[0])) return;
        _injectorCustomJsonPath = files[0];
        InjectorCustomJson.Text = Path.GetFileName(files[0]);
        InjectorCustomJson.ToolTip = T("Select or drop a custom dovi_tool JSON file. Its RPU edits are applied during processing.");
        ValidateInjectorCustomJson();
    }

    private void ValidateInjectorCustomJson()
    {
        if (!HasValidCustomJson())
        {
            SetInputWarning(InjectorCustomWarning, T("Please select a supported input ({0}).", "JSON · RPU edits"));
        }
        else SetInputWarning(InjectorCustomWarning, null);
        UpdateInjectorStartAvailability();
    }
}
