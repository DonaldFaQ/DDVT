using System.Net.Http;
using System.Windows;
using DDVT.Toolset.Core.Tools;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool _checkingToolUpdates;
    private bool _repeatToolUpdateCheck;
    private int _toolUpdateCount;

    private async Task CheckToolUpdatesAsync()
    {
        if (_checkingToolUpdates) { _repeatToolUpdateCheck = true; return; }
        _checkingToolUpdates = true;
        _toolUpdateCount = 0;
        ToolUpdateNotice.Visibility = Visibility.Collapsed;
        if (SimulateAllUpdateLights)
        {
            _toolUpdateCount = 1;
            ToolUpdateLink.Inlines.Clear();
            ToolUpdateLink.Inlines.Add(T("Tool updates: {0}", _toolUpdateCount));
            ToolUpdateNotice.Visibility = Visibility.Visible;
            RefreshOptionsUpdateDots();
            _checkingToolUpdates = false;
            return;
        }
        if (Environment.GetEnvironmentVariable("DDVT_SIMULATE_TOOL_UPDATE") == "1")
        {
            _toolUpdateCount = 1;
            _toolsUpdateAvailable = true;
            RefreshOptionsUpdateDots();
            ToolUpdateLink.Inlines.Clear();
            ToolUpdateLink.Inlines.Add(T("Tool updates: {0}", _toolUpdateCount));
            ToolUpdateNotice.Visibility = Visibility.Visible;
            _checkingToolUpdates = false;
            return;
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = timeout.Token;
        try
        {
            var checks = ToolUpdates.All.Select(async tool =>
            {
                try
                {
                    string? installed = await ToolUpdates.InstalledAsync(new ToolLocator().Find(tool.Exe), tool.Name, token);
                    // A missing or unreadable installed version is actionable even
                    // when automatic checks for installed versions are disabled.
                    if (installed is null) return true;
                    if (tool.Name is "CM Analyze" or "Metafier" || !ToolUpdatePreferences.Enabled(tool.Name))
                        return false;
                    if (tool.Name == "CM Analyze")
                    {
                        var reference = await DolbyHybrikVersions.CheckAsync(token);
                        return reference is not null && ToolUpdates.Newer(reference.Version, installed.Split('-')[0]);
                    }
                    var release = await ToolUpdates.CheckAsync(tool.Name, token);
                    return ToolUpdates.Newer(release.Version, installed);
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
                { return false; }
            }).ToList();
            checks.Add(Task.Run(async () =>
            {
                try
                {
                    if (!ToolUpdatePreferences.Enabled("MKVToolNix")) return false;
                    var installed = MkvToolNixUpdater.InstalledVersion(MkvToolNixUpdater.TargetDirectory(
                        AppSettings.LoadModule("Options")["Mkv"]?.ToString()));
                    return installed is not null && MkvToolNixUpdater.IsNewer((await MkvToolNixUpdater.CheckAsync(token)).Version, installed);
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException) { return false; }
            }, token));
            var results = await Task.WhenAll(checks);
            _toolUpdateCount = results.Count(x => x);
            _toolsUpdateAvailable = _toolUpdateCount > 0;
            _mkvUpdateAvailable = results[^1] && ToolUpdatePreferences.Enabled("MKVToolNix");
            RefreshOptionsUpdateDots();
            ToolUpdateNotice.Visibility = _toolUpdateCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_toolUpdateCount > 0)
                ToolUpdateNotice.BeginAnimation(UIElement.OpacityProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(1, .55, TimeSpan.FromMilliseconds(700))
                    { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
            else ToolUpdateNotice.BeginAnimation(UIElement.OpacityProperty, null);
            ToolUpdateLink.Inlines.Clear();
            ToolUpdateLink.Inlines.Add(T("Tool updates: {0}", _toolUpdateCount));
        }
        catch (OperationCanceledException) { }
        finally
        {
            _checkingToolUpdates = false;
            if (_repeatToolUpdateCheck) { _repeatToolUpdateCheck = false; _ = CheckToolUpdatesAsync(); }
        }
    }

    private void OpenToolUpdatesClick(object sender, RoutedEventArgs e)
    {
        OpenOptionsCategory("Tools");
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
            new Action(() => _toolsOptionsGroup?.BringIntoView()));
    }
}
