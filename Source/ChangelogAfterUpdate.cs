using System.Windows;

namespace DDVT.Toolset;

internal static class ChangelogAfterUpdate
{
    internal static void ShowIfPending(Window owner)
    {
        string marker = Path.Combine(Core.Settings.AppSettings.ExecutableDirectory, ".ddvt-changelog-pending");
        bool test = false;
#if DEBUG
        test = Environment.GetEnvironmentVariable("DDVT_SHOW_CHANGELOG_TEST") == "1";
#endif
        if (!test)
        {
            try
            {
                if (!File.Exists(marker)) return;
                if (!Version.TryParse(File.ReadAllText(marker).Trim(), out var version) ||
                    version.ToString(3) != DdvtVersion.Display) return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return; }
        }

        new ChangelogWindow(owner).ShowDialog();
        if (!test)
        {
            try { File.Delete(marker); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
