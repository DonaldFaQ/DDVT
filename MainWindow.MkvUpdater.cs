using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void AddMkvFolderHeader(StackPanel group, TextBox folder)
    {
        var header = new Grid { Margin = new Thickness(0,10,0,10) };
        var status = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(status);
        var badgeText = new TextBlock();
        var badge = new Border { Child = badgeText, Visibility = Visibility.Collapsed };
        badge.Margin = new Thickness(10,0,0,0);
        var action = new Button { Margin = new Thickness(10,0,0,0), MinWidth = 100, Visibility = Visibility.Collapsed };
        status.Children.Add(badge);
        status.Children.Add(action);
        var restore = new Button { Content = T("Rollback"), Margin = new Thickness(10,0,0,0), MinWidth = 100,
            Visibility = ToolBackup.Available("MKVToolNix") ? Visibility.Visible : Visibility.Collapsed,
            ToolTip = T("Restore the previous tool version.") };
        var rollbackArea = new Grid { HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = true };
        rollbackArea.SetBinding(FrameworkElement.WidthProperty, new System.Windows.Data.Binding("ActualWidth") { Source = folder });
        var rollbackAlignment = new TranslateTransform();
        rollbackArea.RenderTransform = rollbackAlignment;
        header.LayoutUpdated += (_, _) =>
        {
            if (!folder.IsVisible || !header.IsVisible || PresentationSource.FromVisual(header) is not { } source ||
                PresentationSource.FromVisual(folder) != source) return;
            double folderRight = folder.TransformToVisual(header).Transform(new Point(folder.ActualWidth, 0)).X;
            double areaRight = rollbackArea.TransformToVisual(header).Transform(new Point(rollbackArea.ActualWidth, 0)).X;
            double offset = rollbackAlignment.X + folderRight - areaRight;
            if (Math.Abs(offset - rollbackAlignment.X) > 0.1) rollbackAlignment.X = offset;
        };
        restore.HorizontalAlignment = HorizontalAlignment.Right;
        restore.RenderTransform = new TranslateTransform(5, 0);
        rollbackArea.Children.Add(restore);
        header.Children.Add(rollbackArea);
        var updateToggle = new System.Windows.Controls.Primitives.ToggleButton
        {
            Style = (Style)FindResource("Rocker"), Template = (ControlTemplate)FindResource("DdvtTrackOnlyRocker"), Width = 60,
            IsChecked = ToolUpdatePreferences.Enabled("MKVToolNix"), Margin = new Thickness(10,0,0,0),
            ToolTip = T("Automatically check for updates.")
        };
        var updateControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        updateControls.Children.Add(new TextBlock { Text = T("Updates"), VerticalAlignment = VerticalAlignment.Center });
        updateControls.Children.Add(updateToggle);
        updateControls.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.Add(updateControls);
        System.Windows.Automation.AutomationProperties.SetName(updateToggle, T("Updates"));
        CancellationTokenSource? check = null;
        MkvToolNixUpdater.Release? release = null;
        bool installing = false;
        restore.Click += async (_, _) =>
        {
            if (installing || _activeOperationCount > 0) return;
            try { ToolBackup.Rollback("MKVToolNix"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { ToolMessageDialog.Show(this, T("Tool update failed.") + Environment.NewLine + ex.Message, T("Options"), ToolMessageKind.Error); }
            finally
            {
                restore.Visibility = ToolBackup.Available("MKVToolNix") ? Visibility.Visible : Visibility.Collapsed;
                await Refresh();
                await RefreshMissingToolIndicatorsAsync();
                _ = CheckToolUpdatesAsync();
            }
        };
        group.Children.Add(header);

        void ColorBadge(bool newer)
        {
            badgeText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, newer ? "WarningText" : "SuccessText");
        }

        async Task Refresh(bool manual = false)
        {
            if (installing) return;
            check?.Cancel();
            var current = new CancellationTokenSource();
            check = current;
            string directory = MkvToolNixUpdater.TargetDirectory(folder.Text.Trim());
            var installed = MkvToolNixUpdater.InstalledVersion(directory);
            release = null;
            _mkvUpdateAvailable = false;
            RefreshOptionsUpdateDots();
            badge.Visibility = installed is null ? Visibility.Collapsed : Visibility.Visible;
            if (installed is not null) { badgeText.Text = "v" + installed; ColorBadge(false); }
            action.Content = T("Download");
            action.Visibility = installed is null ? Visibility.Visible : Visibility.Collapsed;
            if (!ToolUpdatePreferences.Enabled("MKVToolNix") && !manual)
            {
                if (installed is not null) { action.Content = T("Check"); action.Visibility = Visibility.Visible; }
                if (check == current) check = null;
                current.Dispose();
                return;
            }
            try
            {
                await Task.Delay(350, current.Token);
                var latest = await MkvToolNixUpdater.CheckAsync(current.Token);
                if (current.IsCancellationRequested) return;
                release = latest;
                bool newer = installed is not null && MkvToolNixUpdater.IsNewer(latest.Version, installed);
                _mkvUpdateAvailable = newer;
                RefreshOptionsUpdateDots();
                if (installed is not null) { ColorBadge(newer); badgeText.Text = "v" + installed; }
                action.Content = T(newer ? "Update" : "Download");
                action.Visibility = newer || installed is null ? Visibility.Visible : Visibility.Collapsed;
                action.ToolTip = "v" + latest.Version;
            }
            catch (OperationCanceledException) when (current.IsCancellationRequested) { }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                if (!current.IsCancellationRequested) action.ToolTip = T("Unable to check for MKVToolNix updates.");
            }
            finally { if (check == current) check = null; current.Dispose(); }
        }

        updateToggle.Checked += async (_, _) => { SaveOption(ToolUpdatePreferences.Key("MKVToolNix"), true); await Refresh(); _ = CheckToolUpdatesAsync(); };
        updateToggle.Unchecked += async (_, _) => { SaveOption(ToolUpdatePreferences.Key("MKVToolNix"), false); await Refresh(); _ = CheckToolUpdatesAsync(); };
        folder.TextChanged += async (_, _) => await Refresh();
        header.Unloaded += (_, _) => check?.Cancel();
        action.Click += async (_, _) =>
        {
            if (installing || _activeOperationCount > 0) return;
            if (release is null && ToolUpdatePreferences.Enabled("MKVToolNix") == false &&
                MkvToolNixUpdater.InstalledVersion(MkvToolNixUpdater.TargetDirectory(folder.Text.Trim())) is not null)
            { await Refresh(true); return; }
            installing = true;
            check?.Cancel();
            string target = MkvToolNixUpdater.TargetDirectory(folder.Text.Trim());
            string tools = new ToolLocator().ToolsRoot;
            bool toolsOnly = string.Equals(Path.TrimEndingDirectorySeparator(target),
                Path.TrimEndingDirectorySeparator(tools), StringComparison.OrdinalIgnoreCase);
            action.Content = T("Updating …");
            IsEnabled = false;
            try
            {
                var latest = release ?? await MkvToolNixUpdater.CheckAsync(CancellationToken.None);
                await RunUpdateWithProgressAsync("MKVToolNix", progress => MkvToolNixUpdater.InstallAsync(latest, target, toolsOnly, CancellationToken.None, progress));
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or
                                       InvalidOperationException or TaskCanceledException or System.ComponentModel.Win32Exception)
            {
                IsEnabled = true;
                ToolMessageDialog.Show(this, T("MKVToolNix update failed.") + Environment.NewLine + ex.Message,
                    T("Options"), ToolMessageKind.Error);
            }
            finally
            {
                IsEnabled = true;
                installing = false;
                restore.Visibility = ToolBackup.Available("MKVToolNix") ? Visibility.Visible : Visibility.Collapsed;
                await Refresh();
                await RefreshMissingToolIndicatorsAsync();
                _ = CheckToolUpdatesAsync();
            }
        };
        _ = Refresh();
    }
}
