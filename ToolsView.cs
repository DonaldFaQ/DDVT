using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private static bool ToolsVersionPreview
    {
        get
        {
#if DDVT_TOOLS_VERSION_PREVIEW
            return true;
#else
            return false;
#endif
        }
    }
    private CancellationTokenSource? _toolsCheck;
    private bool _toolInstalling;
    private void AddToolsGroup(StackPanel group)
    {
        _toolsCheck?.Cancel();
        _toolsCheck = new CancellationTokenSource();
        var token = _toolsCheck.Token;
        var rows = new StackPanel();
        Grid.SetIsSharedSizeScope(rows, true);
        group.Children.Add(rows);
        var toolGrids = new List<Grid>();
        var availableBadges = new HashSet<Border>();
        bool showAvailableColumn = false;
        void Cell(Grid grid, UIElement element, int col)
        {
            if ((col is 0 or 2 or 3 or 4) && element is FrameworkElement item)
            {
                var margin = item.Margin;
                item.Margin = new Thickness(margin.Left, margin.Top, margin.Right + 10, margin.Bottom);
            }
            Grid.SetColumn(element, col);
            grid.Children.Add(element);
        }
        Grid Row()
        {
            var grid = new Grid { Margin = new Thickness(0,8,0,8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "ToolName" });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "InstalledVersion" });
            grid.ColumnDefinitions.Add(showAvailableColumn
                ? new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "AvailableVersion" }
                : new ColumnDefinition { Width = new GridLength(0) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "ToolAction" });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            toolGrids.Add(grid);
            return grid;
        }
        var header = Row();
        foreach (var (label, col) in new[] { ("Tool", 0), ("Current version", 2), ("New version", 3), ("Action", 4), ("Updates", 5) })
            Cell(header, new TextBlock { Text = T(label), HorizontalAlignment = col is 4 or 5 ? HorizontalAlignment.Center : HorizontalAlignment.Left, TextAlignment = TextAlignment.Center, Foreground = (Brush)FindResource("TextMuted"),
                FontWeight = FontWeights.SemiBold }, col);
        foreach (var label in header.Children.OfType<TextBlock>().Where(e => Grid.GetColumn(e) is 2 or 3))
        {
            var margin = label.Margin;
            label.Margin = new Thickness(margin.Left, margin.Top, 20, margin.Bottom);
        }
        rows.Children.Add(header);
        var availableHeader = header.Children.Cast<UIElement>().First(e => Grid.GetColumn(e) == 3);
        availableHeader.Visibility = Visibility.Collapsed;
        void RefreshAvailableColumn(Border badge, bool visible)
        {
            if (visible) availableBadges.Add(badge); else availableBadges.Remove(badge);
            bool show = availableBadges.Count > 0;
            if (show == showAvailableColumn) return;
            showAvailableColumn = show;
            availableHeader.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            foreach (var grid in toolGrids)
            {
                var column = grid.ColumnDefinitions[3];
                column.SharedSizeGroup = null;
                column.Width = show ? GridLength.Auto : new GridLength(0);
                if (show) column.SharedSizeGroup = "AvailableVersion";
            }
        }
        foreach (var tool in ToolUpdates.All)
        {
            rows.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("AccentDark"), Opacity = .5 });
            var row = Row();
            var title = new TextBlock { Text = tool.Name, FontSize = 19, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center };
            var badgeText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
            var badge = new Border { Child = badgeText, Padding = new Thickness(0), CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0) };
            badge.Margin = new Thickness(0);
            badge.ToolTip = T("Installed version of {0}.", tool.Name);
            var newVersion = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
            newVersion.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
            var newVersionBadge = new Border { Child = newVersion, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            newVersionBadge.Margin = new Thickness(0);
            newVersionBadge.ToolTip = T("Available version of {0}.", tool.Name);
            newVersionBadge.IsVisibleChanged += (_, e) =>
            {
                if ((bool)e.NewValue)
                    newVersionBadge.BeginAnimation(UIElement.OpacityProperty,
                        new System.Windows.Media.Animation.DoubleAnimation(1, 0.55, TimeSpan.FromMilliseconds(700))
                        { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
                else newVersionBadge.BeginAnimation(UIElement.OpacityProperty, null);
            };
            void SetNewVersion(string? version)
            {
                newVersion.Text = version is null ? string.Empty : "v" + version;
                newVersionBadge.Visibility = version is null ? Visibility.Collapsed : Visibility.Visible;
                RefreshAvailableColumn(newVersionBadge, version is not null);
            }
            var button = new Button { Content = T("Update"), MinWidth = 100, IsEnabled = false,
                ToolTip = T("Download or update {0}.", tool.Name) };
            ToolTipService.SetShowOnDisabled(button, true);
            ComboBox? mp4Mode = null;
            if (tool.Name == "MP4Box")
            {
                string? detectedMode = ToolUpdates.DetectMp4BoxMode(new ToolLocator().Find(tool.Exe));
                if (detectedMode is not null)
                {
                    SaveOption("Mp4BoxInstalledMode", detectedMode);
                    SaveOption("Mp4BoxBuildMode", detectedMode);
                }
                var details = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                details.Children.Add(title);
                mp4Mode = new ComboBox { Margin = new Thickness(10,0,12,0), MinWidth = 160, VerticalAlignment = VerticalAlignment.Center };
                mp4Mode.ToolTip = T("Select the MP4Box build type to install or update.");
                mp4Mode.Items.Add(new ComboBoxItem { Content = T("GPAC package"), ToolTip = T("Install MP4Box from the GPAC package.") });
                mp4Mode.Items.Add(new ComboBoxItem { Content = T("Static EXE"), ToolTip = T("Build a standalone MP4Box executable from source.") });
                mp4Mode.SelectedIndex = ToolUpdates.Mp4BoxMode == "Static" ? 1 : 0;
                details.Children.Add(mp4Mode);
                Cell(row, details, 0);
            }
            else Cell(row, title, 0);
            Cell(row, badge, 2);
            Cell(row, newVersionBadge, 3);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(button);
            if (tool.Name is not ("CM Analyze" or "Metafier") && ToolBackup.Available(tool.Name))
            {
                var restore = new Button { Content = T("Rollback"), Margin = new Thickness(10,0,0,0) };
                restore.ToolTip = T("Restore the previous tool version.");
                restore.Click += (_, _) =>
                {
                    if (_toolInstalling || _activeOperationCount > 0) return;
                    try { ToolBackup.Rollback(tool.Name); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { ToolMessageDialog.Show(this, T("Tool update failed.") + Environment.NewLine + ex.Message, T("Tools"), ToolMessageKind.Error); }
                    finally { if (_currentModule == "Options") ShowOptions(); }
                };
                actions.Children.Add(restore);
            }
            Cell(row, actions, 4);
            var updateToggle = new System.Windows.Controls.Primitives.ToggleButton
            {
                Style = (Style)FindResource("Rocker"), Width = 60, HorizontalAlignment = HorizontalAlignment.Center,
                Template = (ControlTemplate)FindResource("DdvtTrackOnlyRocker"),
                IsChecked = ToolUpdatePreferences.Enabled(tool.Name),
                Margin = new Thickness(0), ToolTip = T("Automatically check for updates.")
            };
            System.Windows.Automation.AutomationProperties.SetName(updateToggle, T("Updates"));
            Cell(row, updateToggle, 5);
            rows.Children.Add(row);
            var path = new ToolLocator().Find(tool.Exe);
            ToolUpdates.Release? release = null;
            bool needsDownload = path is null;
            void SetBadge(string text, bool update)
            {
                badgeText.Text = text;
                badge.Visibility = Visibility.Visible;
                badgeText.SetResourceReference(TextBlock.ForegroundProperty, update ? "WarningText" : "SuccessText");
            }
            int checkVersion = 0;
            async Task Check(bool manual = false)
            {
                int currentCheck = ++checkVersion;
                SetNewVersion(null);
                if (ToolsVersionPreview && tool.Name == "dovi_tool")
                {
                    SetBadge("v3.0.0", true);
                    SetNewVersion("3.1.0");
                    button.Content = T("Update");
                    button.IsEnabled = false;
                    return;
                }
                try
                {
                    path = new ToolLocator().Find(tool.Exe);
                    string? installed = await ToolUpdates.InstalledAsync(path, tool.Name, token);
                    if (token.IsCancellationRequested || currentCheck != checkVersion) return;
                    needsDownload = installed is null;
                    if (installed is null) { badge.Visibility = Visibility.Collapsed; button.Content = T("Download"); }
                    else SetBadge("v" + installed, false);
                    if (ToolsVersionPreview) { button.IsEnabled = false; return; }
                    if (!ToolUpdatePreferences.Enabled(tool.Name) && !manual)
                    {
                        release = null;
                        button.Content = T(installed is null ? "Download" : "Check");
                        button.Visibility = Visibility.Visible;
                        button.IsEnabled = true;
                        return;
                    }
                    var checkedRelease = await ToolUpdates.CheckAsync(tool.Name, token);
                    if (token.IsCancellationRequested || currentCheck != checkVersion) return;
                    release = checkedRelease;
                    bool newer = installed is not null && ToolUpdates.Newer(release.Version, installed);
                    bool modeChanged = tool.Name == "MP4Box" && ToolUpdates.Mp4BoxMode != ToolUpdates.InstalledMp4BoxMode;
                    if (installed is null || newer) SetNewVersion(release.Version);
                    if (newer && installed is not null) SetBadge("v" + installed, true);
                    button.Content = T(installed is null ? "Download" : "Update");
                    button.Visibility = installed is null || newer || modeChanged ? Visibility.Visible : Visibility.Hidden;
                    button.IsEnabled = true;
                    button.ToolTip = T("Download or update {0}.", tool.Name) + Environment.NewLine + "v" + release.Version;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
                {
                    if (token.IsCancellationRequested || currentCheck != checkVersion) return;
                    button.Content = T(needsDownload ? "Download" : "Check");
                    button.IsEnabled = true;
                    button.ToolTip = T("Unable to check for updates.");
                }
            }
            Func<Task>? refreshCm = null;
            updateToggle.Checked += (_, _) =>
            {
                SaveOption(ToolUpdatePreferences.Key(tool.Name), true);
                release = null;
                if (refreshCm is not null) _ = refreshCm(); else _ = Check();
                _ = CheckToolUpdatesAsync();
            };
            updateToggle.Unchecked += (_, _) =>
            {
                SaveOption(ToolUpdatePreferences.Key(tool.Name), false);
                ++checkVersion;
                release = null;
                if (tool.Name is "CM Analyze" or "Metafier") _ = ShowCmVersionForToggle();
                else _ = Check();
                _ = CheckToolUpdatesAsync();
            };
            async Task ShowCmVersionForToggle()
            {
                path = new ToolLocator().Find(tool.Exe);
                string? installed = await ToolUpdates.InstalledAsync(path, tool.Name, token);
                if (token.IsCancellationRequested || ToolBackup.Available(tool.Name) ||
                    ToolBackup.LegacyAvailable(tool.Name)) return;
                button.Content = T(installed is null ? "Download" : "Update");
                button.Visibility = Visibility.Visible;
                button.IsEnabled = true;
            }
            if (mp4Mode is not null)
            {
                mp4Mode.SelectionChanged += (_, _) =>
                {
                    SaveOption("Mp4BoxBuildMode", mp4Mode.SelectedIndex == 1 ? "Static" : "Package");
                    release = null;
                    button.IsEnabled = false;
                    _ = Check();
                };
            }
            if (tool.Name is "CM Analyze" or "Metafier")
            {
                bool isMetafier = tool.Name == "Metafier";
                string? installedVersion = null;
                bool rollback = ToolBackup.Available(tool.Name) || ToolBackup.LegacyAvailable(tool.Name);
                button.Content = T(rollback ? "Rollback" : "Update");
                button.IsEnabled = false;
                button.Visibility = rollback ? Visibility.Visible : Visibility.Hidden;
                async Task ShowCmVersion()
                {
                    SetNewVersion(null);
                    path = new ToolLocator().Find(tool.Exe);
                    installedVersion = await ToolUpdates.InstalledAsync(path, tool.Name, token);
                    if (token.IsCancellationRequested) return;
                    if (installedVersion is null)
                    {
                        badge.Visibility = Visibility.Collapsed;
                        if (!rollback) button.Content = T("Download");
                        button.Visibility = Visibility.Visible;
                        button.IsEnabled = true;
                        return;
                    }
                    SetBadge("v" + installedVersion, false);
                    if (ToolsVersionPreview) { button.IsEnabled = false; return; }
                    button.IsEnabled = true;
                    if (rollback) return;
                    if (!ToolUpdatePreferences.Enabled(tool.Name))
                    {
                        button.Content = T("Update");
                        button.Visibility = Visibility.Visible;
                        return;
                    }
                    var reference = await DolbyHybrikVersions.CheckAsync(token);
                    if (token.IsCancellationRequested || !ToolUpdatePreferences.Enabled(tool.Name)) return;
                    if (reference is null)
                    {
                        button.Visibility = Visibility.Visible;
                        button.ToolTip = T("Unable to check for updates.");
                        return;
                    }
                    badge.ToolTip = T("Dolby Hybrik reference version: {0}", reference.Version) + Environment.NewLine + reference.Page;
                    if (ToolUpdates.Newer(reference.Version, installedVersion.Split('-')[0]))
                    {
                        SetNewVersion(reference.Version);
                        SetBadge("v" + installedVersion, true);
                        button.Visibility = Visibility.Visible;
                        button.ToolTip = badge.ToolTip;
                    }
                }
                button.Click += async (_, _) =>
                {
                    if (_toolInstalling || _activeOperationCount > 0) return;
                    if (rollback)
                    {
                        try { if (ToolBackup.Available(tool.Name)) ToolBackup.Rollback(tool.Name); else ToolBackup.RollbackLegacy(tool.Name); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        { ToolMessageDialog.Show(this, T("Tool update failed.") + Environment.NewLine + ex.Message, T("Tools"), ToolMessageKind.Error); }
                        finally { if (_currentModule == "Options") ShowOptions(); }
                        return;
                    }
                    if (installedVersion is not null && !ToolMessageDialog.Show(this,
                        (isMetafier ? T("A newer version of Metafier may be incompatible with the current Generator functions.") : T("A newer version of cm_analyze may be incompatible with the current Generator functions.")) + Environment.NewLine + Environment.NewLine +
                        T("Your current version will be backed up. You can restore it and its tool path using Rollback.") + Environment.NewLine + Environment.NewLine +
                        T("Do you really want to update?"),
                        T("Compatibility warning"), ToolMessageKind.Warning, ToolMessageButtons.YesNo)) return;
                    try
                    {
                        var choice = MessageBox.Show(this, (isMetafier ? T("Metafier is available from the Dolby Customer portal. Open the portal to obtain the Windows package, then select metafier.exe.") : T("CM Analyze is available from the Dolby Customer portal. Open the portal to obtain the Windows package, then select cm_analyze.exe.")), T(tool.Name), MessageBoxButton.OKCancel, MessageBoxImage.Information);
                        if (choice != MessageBoxResult.OK) return;
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://professionalsupport.dolby.com/s/dolby-vision-professional-tools") { UseShellExecute = true });
                        var picker = new Microsoft.Win32.OpenFileDialog { Title = isMetafier ? T("Select metafier.exe") : T("Select cm_analyze.exe"), InitialDirectory = new ToolLocator().ToolsRoot, Filter = tool.Exe + "|" + tool.Exe, CheckFileExists = true };
                        if (picker.ShowDialog(this) != true) return;
                        string source = picker.FileName;
                        if (!Path.GetFileName(source).Equals(tool.Exe, StringComparison.OrdinalIgnoreCase)) return;
                        string target = path ?? Path.Combine(new ToolLocator().ToolsRoot, tool.Exe);
                        if (Path.GetFullPath(source).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return;
                        string? version = await ToolUpdates.InstalledAsync(source, tool.Name, token);
                        if (version is null) throw new IOException(isMetafier ? T("The selected Metafier version could not be read.") : T("The selected CM Analyze version could not be read."));
                        ToolBackup.Install(tool.Name, [(source, target)]);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
                    { ToolMessageDialog.Show(this, T("Tool update failed.") + Environment.NewLine + ex.Message, T("Tools"), ToolMessageKind.Error); }
                    finally { if (_currentModule == "Options") ShowOptions(); }
                };
                refreshCm = ShowCmVersion;
                _ = ShowCmVersion();
                continue;
            }
            button.Click += async (_, _) =>
            {
                if (_toolInstalling) return;
                if (release is null && !needsDownload) { button.IsEnabled = false; await Check(true); return; }
                if (_activeOperationCount > 0) return;
                _toolInstalling = true;
                bool installedSuccessfully = false;
                object previousButtonContent = button.Content;
                IsEnabled = false;
                button.Content = T(needsDownload ? "Downloading …" : "Updating …");
                try
                {
                    release ??= await ToolUpdates.CheckAsync(tool.Name, token);
                    string target = tool.Name == "MP4Box" ? Path.Combine(new ToolLocator().ToolsRoot, "GPAC")
                        : tool.Name == "HDR-Analyze" && path is null ? Path.Combine(new ToolLocator().ToolsRoot, "hdr-analyze")
                        : path is null ? new ToolLocator().ToolsRoot : Path.GetDirectoryName(path)!;
                    try
                    {
                        await RunUpdateWithProgressAsync(tool.Name, progress => ToolUpdates.InstallAsync(tool, release, target, CancellationToken.None, progress));
                    }
                    catch (Mp4BoxBuildToolsMissingException)
                    {
                        if (!ToolMessageDialog.Show(this,
                            T("MP4Box requires Microsoft C++ Build Tools for a static build. Install them now using the official Microsoft installer? This requires administrator approval and may download several GB. Review the Microsoft license terms in the installer."),
                            T("Tools"), ToolMessageKind.Warning, ToolMessageButtons.YesNo)) return;
                        bool installed = await Mp4BoxBuilder.InstallBuildToolsAsync(CancellationToken.None);
                        if (!installed) return;
                        await RunUpdateWithProgressAsync(tool.Name, progress => ToolUpdates.InstallAsync(tool, release, target, CancellationToken.None, progress));
                    }
                    if (tool.Name == "MP4Box") SaveOption("Mp4BoxInstalledMode", release.Extension == ".gpac-src" ? "Static" : "Package");
                    installedSuccessfully = true;
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException or
                                           InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
                {
                    ToolMessageDialog.Show(this, T("Tool update failed.") + Environment.NewLine + ex.Message,
                        T("Tools"), ToolMessageKind.Error);
                }
                finally
                {
                    IsEnabled = true;
                    _toolInstalling = false;
                    if (installedSuccessfully && _currentModule == "Options") ShowOptions();
                    else
                    {
                        button.Content = previousButtonContent;
                        button.IsEnabled = true;
                    }
                }
            };
            _ = Check();
        }
    }
}
