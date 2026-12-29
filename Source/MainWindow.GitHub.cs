using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private const string ProjectUrl = "https://github.com/" + DdvtReleaseUpdater.Repository;
    private DdvtReleaseUpdater.Release? _ddvtRelease;
    private bool _simulateDdvtUpdate;
    private static string SimulatedVersion => new Version(DdvtVersion.Value.Major, DdvtVersion.Value.Minor, Math.Max(0, DdvtVersion.Value.Build) + 1).ToString(3);
    private bool _ddvtDialogOpen;

    private async Task CheckForUpdatesAsync()
    {
        _ = CheckToolUpdatesAsync();
        if (SimulateAllUpdateLights)
        {
            _simulateDdvtUpdate = true;
            DdvtUpdateIndicator.ToolTip = T("DDVT update available");
            DdvtUpdateIndicator.Visibility = Visibility.Visible;
            RefreshOptionsUpdateDots();
            return;
        }
        _simulateDdvtUpdate = Environment.GetEnvironmentVariable("DDVT_SIMULATE_UPDATE") == "1";
        try
        {
            if (!_simulateDdvtUpdate) _ddvtRelease = await DdvtReleaseUpdater.CheckAsync();
            if (!_simulateDdvtUpdate && _ddvtRelease is null) return;
            DdvtUpdateIndicator.ToolTip = T("DDVT update available") + " · " +
                T("Version {0}", _simulateDdvtUpdate ? SimulatedVersion : _ddvtRelease!.Version.ToString());
            DdvtUpdateIndicator.Visibility = Visibility.Visible;
            void ShowNotice()
            {
                if (!IsDdvtUpdatePromptEnabled()) return;
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
                {
                    if (IsDdvtUpdatePromptEnabled()) await ShowDdvtUpdateDialogAsync();
                }));
            }
            if (IsLoaded) ShowNotice();
            else Loaded += (_, _) => ShowNotice();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or FormatException or KeyNotFoundException)
        {
            // An unavailable release feed does not prevent startup.
        }
    }

    private static bool IsDdvtUpdatePromptEnabled() =>
        !bool.TryParse(DDVT.Toolset.Core.Settings.AppSettings.LoadModule("Options")["DdvtUpdatePrompt"]?.ToString(), out bool enabled) || enabled;
    private async Task ShowDdvtUpdateDialogAsync()
    {
        if (_ddvtDialogOpen || (!_simulateDdvtUpdate && _ddvtRelease is null)) return;
        _ddvtDialogOpen = true;
        try
        {
            string current = DdvtVersion.Display; // Current executable version.

            string latest = _simulateDdvtUpdate ? SimulatedVersion : _ddvtRelease!.Version.ToString();
            if (new DdvtUpdateDialog(this, current, latest, _simulateDdvtUpdate).ShowDialog() != true) return;
            if (_activeOperationCount > 0)
            {
                ToolMessageDialog.Show(this, T("Finish the current operation before updating."),
                    T("DDVT update available"), ToolMessageKind.Warning);
                return;
            }
            if (_simulateDdvtUpdate)
            {
                await RunUpdateWithProgressAsync("DDVT Toolset", async progress =>
                {
                    for (int i = 0; i <= 10; i++)
                    {
                        progress.Report(new(false, i * 5_000_000L, 50_000_000));
                        await Task.Delay(100);
                    }
                    progress.Report(new(true));
                    await Task.Delay(500);
                });
                return;
            }
            string? stage = null;
            try
            {
                IsEnabled = false;
                await RunUpdateWithProgressAsync("DDVT Toolset", async progress =>
                    stage = await DdvtReleaseUpdater.StageAsync(_ddvtRelease!, progress));
                DdvtReleaseUpdater.LaunchHelper(stage!);
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                IsEnabled = true;
                if (stage is not null)
                    try { Directory.Delete(stage, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                ToolMessageDialog.Show(this, T("DDVT update failed.") + Environment.NewLine + ex.Message,
                    T("DDVT update available"), ToolMessageKind.Error);
            }
            finally { IsEnabled = true; }
        }
        finally { _ddvtDialogOpen = false; }
    }

    private void OpenProjectClick(object sender, RoutedEventArgs e) => OpenGitHubUrl(ProjectUrl);
    private async void OpenUpdateClick(object sender, RoutedEventArgs e) => await ShowDdvtUpdateDialogAsync();
    private static void OpenGitHubUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
