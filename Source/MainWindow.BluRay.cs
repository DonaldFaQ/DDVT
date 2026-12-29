using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private static bool _isoMountNoticeShown;

    internal static void ShowIsoMountNotice(string path, System.Windows.Window owner)
    {
        if (_isoMountNoticeShown || !Path.GetExtension(path).Equals(".iso", StringComparison.OrdinalIgnoreCase)) return;
        if (bool.TryParse(AppSettings.LoadModule("MediaInfo")["HideIsoMountNotice"]?.ToString(), out bool hidden) && hidden) return;
        _isoMountNoticeShown = true;
        string message = T("To speed up processing, DDVT mounts the Blu-ray ISO as a read-only virtual drive and reads data directly from it.")
            + Environment.NewLine + Environment.NewLine
            + T("DDVT temporarily mounts the ISO without a drive letter during processing. While mounted, Windows may block write access to the ISO file. Use the pulsing eject button to release it manually. Ejecting cancels running analyses. If the ISO is deleted, moved or renamed during the session, further processing requires selecting it again.");
        var dialog = new ToolMessageWindow(message, T("Blu-ray ISO mounting"), ToolMessageKind.Information,
            ToolMessageButtons.Ok, showDismissOption: true) { Owner = owner };
        if (dialog.ShowDialog() == true && dialog.DismissPermanently)
        {
            string? error = AppSettings.SaveModuleValue("MediaInfo", "HideIsoMountNotice", true);
            if (error is not null) ToolMessageDialog.Show(owner, error, T("Error"), ToolMessageKind.Error);
        }
    }

    private async Task SelectBluRayPlaylistAsync(string path, CancellationTokenSource cancellation)
    {
        bool Current() => !cancellation.IsCancellationRequested && _sourceValidation == cancellation &&
            _currentModule == "MediaInfo" && string.Equals(InputPath.Text.Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase);
        try
        {
            await Task.Delay(250, cancellation.Token);
            if (!Current()) return;
            ShowIsoMountNotice(path, this);
            if (!Current()) return;
            using var mountAccess = await Task.Run(() => BluRayIsoMounts.AcquireIso(path), cancellation.Token);
            var (disc, playlists) = await Task.Run(() => BluRayPlaylists.Read(path), cancellation.Token);
            using (disc)
            {
                if (!Current()) return;
                if (playlists.Count == 0)
                {
                    SetInputWarning(SourceInputWarning, T("No Blu-ray playlists found."));
                    return;
                }
                var dialog = new BluRayPlaylistWindow(this, playlists);
                if (dialog.ShowDialog() != true || dialog.Selected is null) return;
                var selected = dialog.Selected;
                SetMediaInfoProgressBadge(T("Reading video information …"));
                string clip = await Task.Run(() => disc.Resolve(selected), cancellation.Token);
                BluRayPlaylists.MarkClip(clip, path, selected);
                if (!Current() || !await BluRayPlaylistSelection.SelectStreamAsync(this, clip, cancellation.Token)) return;
                if (Current()) { InputPath.Text = clip; UpdateSourcePathDisplay(); }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or System.Runtime.InteropServices.COMException or SevenZipExtractor.SevenZipException)
        {
            if (Current()) SetInputWarning(SourceInputWarning, T("The Blu-ray playlist or video clip could not be read."));
        }
        finally
        {
            if (_sourceValidation == cancellation) _sourceValidation = null;
            cancellation.Dispose();
        }
    }
}
public partial class MainWindow
{
    private void MountButton_Loaded(object sender, System.Windows.RoutedEventArgs e)
    {
        ((System.Windows.Controls.Button)sender).ToolTip = T("Eject the mounted Blu-ray ISO. Running analyses and preview rendering will be cancelled. The ISO can be mounted again when needed.");
        BluRayIsoMounts.Changed += UpdateMountButton;
        UpdateMountButton();
    }
    private void MountButton_Unloaded(object sender, System.Windows.RoutedEventArgs e)
    {
        BluRayIsoMounts.Changed -= UpdateMountButton;
    }
    private void UpdateMountButton()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (UnmountButton is null || ModuleSourceFileResetButton is null || InputPath is null) return;
            bool mounted = BluRayIsoMounts.IsOwnedMountFor(InputPath.Text.Trim());
            ModuleSourceFileResetButton.Visibility = mounted ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            UnmountButton.Visibility = mounted ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            UnmountButton.IsEnabled = mounted;
            if (mounted)
            {
                if (!UnmountButton.HasAnimatedProperties)
                    UnmountButton.BeginAnimation(System.Windows.UIElement.OpacityProperty,
                        new System.Windows.Media.Animation.DoubleAnimation(1, 0.55, TimeSpan.FromSeconds(0.8))
                        { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
            }
            else UnmountButton.BeginAnimation(System.Windows.UIElement.OpacityProperty, null);
            CompactUnmountButton.Visibility = BluRayIsoMounts.HasOwnedMounts
                ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        });
    }
    private void Unmount_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        _fileAnalysisCancellation?.Cancel();
        BluRayIsoMounts.Shutdown();
    }
}
