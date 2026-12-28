using Microsoft.Win32;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DDVT.Toolset;

internal static class WindowsIntegration
{
    private const string FileMenu = @"Software\Classes\*\shell\MenuDDVT";
    private const string DirectoryMenu = @"Software\Classes\Directory\shell\MenuDDVT";
    private const string BackgroundMenu = @"Software\Classes\Directory\Background\shell\MenuDDVT";
    private const string DesktopMenu = @"Software\Classes\DesktopBackground\Shell\MenuDDVT";
    private static readonly string[] MenuPaths = [FileMenu, DirectoryMenu, BackgroundMenu, DesktopMenu];
    private static readonly string[] LegacyMenuPaths =
    [
        @"Software\Classes\*\shell\DDVT MediaInfo",
        @"Software\Classes\*\shell\DDVTToolset",
        @"Software\Classes\Directory\Background\shell\DDVTToolset",
        @"Software\Classes\DesktopBackground\Shell\DDVTToolset"
    ];
    private sealed record ShellModule(string Name, string Switch, int Icon);
    private static readonly ShellModule[] ShellModules =
    [
        new("Hybrid", "-hybrid", 103), new("Injector", "-inject", 104),
        new("Demuxer", "-demux", 105), new("Remover", "-remove", 106),
        new("MKV to MP4", "-mkvtomp4", 107), new("Generator", "-generate", 108)
    ];
    private static string Exe => Environment.ProcessPath ?? throw new IOException("Application path unavailable.");
    private static string Folder(Environment.SpecialFolder folder)
    {
        string path = Environment.GetFolderPath(folder);
        return string.IsNullOrEmpty(path) ? throw new IOException("Windows folder is unavailable.") : path;
    }
    private static IEnumerable<(string Path, string Arguments, int Icon)> ModuleShortcuts =>
        ShellModules.Select(m => (Path.Combine(Folder(Environment.SpecialFolder.Programs), "DDVT-Toolset", "DDVT " + m.Name + ".lnk"), m.Switch, m.Icon))
        .Append((Path.Combine(Folder(Environment.SpecialFolder.Programs), "DDVT-Toolset", "DDVT MediaInfo.lnk"), "-mediainfo", 109));
    private static string[] ShortcutPaths =>
    [
        Path.Combine(Folder(Environment.SpecialFolder.DesktopDirectory), "DDVT-Toolset.lnk"),
        Path.Combine(Folder(Environment.SpecialFolder.Programs), "DDVT-Toolset", "DDVT-Toolset.lnk")
    ];
    private static IEnumerable<string> KnownShortcutPaths
    {
        get
        {
            string desktop = Folder(Environment.SpecialFolder.DesktopDirectory);
            string programs = Folder(Environment.SpecialFolder.Programs);
            foreach (var shortcut in ModuleShortcuts) yield return shortcut.Path;
            foreach (string name in new[] { "DDVT-Toolset.lnk", "DDVT-Toolset - Verknüpfung.lnk", "DDVT-Toolset - Shortcut.lnk" })
            {
                yield return Path.Combine(desktop, name);
                yield return Path.Combine(programs, name);
                yield return Path.Combine(programs, "DDVT-Toolset", name);
            }
        }
    }

    private static bool IsDdvtShortcut(string path)
    {
        if (!File.Exists(path)) return false;
        object? shell = null, shortcut = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null || (shell = Activator.CreateInstance(type)) is null) return false;
            shortcut = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, path);
            string? target = Invoke(shortcut, "TargetPath", BindingFlags.GetProperty) as string;
            return !string.IsNullOrEmpty(target) &&
                (string.Equals(target, Exe, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(Path.GetFileName(target), "DDVT-Toolset.exe", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or TargetInvocationException) { return false; }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (shell is not null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }
    private static string MediaInfoSendToPath => Path.Combine(Folder(Environment.SpecialFolder.SendTo), "DDVT MediaInfo.lnk");
    private static string SendToPath => Path.Combine(Folder(Environment.SpecialFolder.SendTo), "DDVT-Toolset.lnk");

    internal static bool ShellEnabled()
    {
        try
        {
            return MenuPaths.All(path =>
            {
                using var key = Registry.CurrentUser.OpenSubKey(path);
                return key?.GetValue("DDVTMenuVersion") is int version && version == 11;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    internal static void MigrateShellMenu()
    {
        try
        {
            if (ShortcutPointsTo(MediaInfoSendToPath, Exe) || (ShortcutPointsTo(SendToPath, Exe) && !File.Exists(MediaInfoSendToPath))) SetShortcut(MediaInfoSendToPath, Exe, true, "-mediainfo -i");
            if (ShortcutsEnabled() && ModuleShortcuts.Any(link => !File.Exists(link.Path))) SetShortcutsEnabled(true);
            if (ShellEnabled()) return;
            bool installed = LegacyMenuPaths.Concat(MenuPaths).Any(path =>
            {
                using var key = Registry.CurrentUser.OpenSubKey(path);
                return key is not null;
            });
            if (installed) SetShellEnabled(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { CrashLog.Write("Explorer menu migration", ex, false); }
    }

    internal static bool ShortcutsEnabled() => KnownShortcutPaths.Any(IsDdvtShortcut);
    internal static bool SendToEnabled() => ShortcutPointsTo(SendToPath, Exe) || ShortcutPointsTo(MediaInfoSendToPath, Exe);

    internal static void SetShellEnabled(bool enabled)
    {
        // Remove the complete owned trees first, including entries from older releases.
        foreach (string path in MenuPaths.Concat(LegacyMenuPaths))
            Registry.CurrentUser.DeleteSubKeyTree(path, false);
        if (!enabled) { NotifyShell(); return; }

        string exe = Exe;
        string quotedExe = "\"" + exe + "\"";
        void AddCommand(RegistryKey parent, string keyName, string label, int icon, string arguments)
        {
            using var item = parent.CreateSubKey(keyName);
            item.SetValue("MUIVerb", label);
            item.SetValue("Icon", exe + ",-" + icon);
            using var command = item.CreateSubKey("command");
            command.SetValue("", quotedExe + arguments);
        }
        void AddCascade(string path, bool directory, bool background = false)
        {
            using var menu = Registry.CurrentUser.CreateSubKey(path);
            menu.SetValue("MUIVerb", "DDVT Toolset");
            menu.SetValue("Icon", exe + ",-102");

            menu.SetValue("MultiSelectModel", "Single");
            menu.SetValue("DDVTMenuVersion", 11, RegistryValueKind.DWord);
            menu.SetValue("SubCommands", "");
            using var children = menu.CreateSubKey("shell");
            if (!directory && !background) AddCommand(children, "00Toolset", "DDVT Toolset", 102, " -i \"%1\"");
            int index = 1;
            foreach (var module in ShellModules)
            {
                if (directory && !background && module.Switch is not ("-hybrid" or "-remove" or "-mkvtomp4")) continue;
                AddCommand(children, $"{index++:00}{module.Name.Replace(" ", "")}", module.Name,
                    module.Icon, " " + module.Switch + (background ? "" : " -i \"%1\""));
            }
        }
        AddCascade(FileMenu, false);
        using (var mediaInfo = Registry.CurrentUser.CreateSubKey(@"Software\Classes\*\shell\DDVT MediaInfo"))
        {
            mediaInfo.SetValue("MUIVerb", "DDVT MediaInfo");
            mediaInfo.SetValue("Icon", exe + ",-109");
            using var command = mediaInfo.CreateSubKey("command");
            command.SetValue("", quotedExe + " -mediainfo -i \"%1\"");
        }
        AddCascade(DirectoryMenu, true);
        void AddBackgroundLauncher(string path)
        {
            using var menu = Registry.CurrentUser.CreateSubKey(path);
            menu.SetValue("MUIVerb", "DDVT Toolset");
            menu.SetValue("Icon", exe + ",-102");
            menu.SetValue("DDVTMenuVersion", 11, RegistryValueKind.DWord);
            using var command = menu.CreateSubKey("command");
            command.SetValue("", quotedExe);
        }
        AddBackgroundLauncher(BackgroundMenu);
        AddBackgroundLauncher(DesktopMenu);
        NotifyShell();
    }
    internal static void SetShortcutsEnabled(bool enabled)
    {
        if (enabled)
        {
            foreach (string path in ShortcutPaths) SetShortcut(path, Exe, true);
            foreach (var link in ModuleShortcuts) SetShortcut(link.Path, Exe, true, link.Arguments, link.Icon);
        }
        else
        {
            foreach (string path in KnownShortcutPaths)
            {
                if (!IsDdvtShortcut(path)) continue;
                File.Delete(path);
                if (File.Exists(path)) throw new IOException("Unable to remove shortcut: " + path);
            }
        }
        NotifyShell();
    }
    internal static void SetSendToEnabled(bool enabled)
    {
        SetShortcut(SendToPath, Exe, enabled);
        SetShortcut(MediaInfoSendToPath, Exe, enabled, "-mediainfo -i");
        NotifyShell();
    }

    private static bool ShortcutPointsTo(string path, string exe)
    {
        if (!File.Exists(path)) return false;
        object? shell = null, shortcut = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return false;
            shell = Activator.CreateInstance(type);
            if (shell is null) return false;
            shortcut = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, path);
            return string.Equals(Invoke(shortcut, "TargetPath", BindingFlags.GetProperty) as string, exe, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or TargetInvocationException) { return false; }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (shell is not null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }
    private static object Invoke(object target, string name, BindingFlags flags, params object[] args) =>
        target.GetType().InvokeMember(name, flags, null, target, args)!;

    private static void SetShortcut(string path, string exe, bool enabled, string arguments = "", int icon = 102)
    {
        if (!enabled && !File.Exists(path)) return;
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new IOException("Windows shortcut service is unavailable.");
        object shell = Activator.CreateInstance(type)!;
        object? shortcut = null;
        try
        {
            shortcut = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, path);
            if (File.Exists(path))
            {
                string? target = Invoke(shortcut, "TargetPath", BindingFlags.GetProperty) as string;
                if (!string.Equals(target, exe, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(Path.GetFileName(target), "DDVT-Toolset.exe", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("A shortcut with this name belongs to another application: " + path);
            }
            if (!enabled) { File.Delete(path); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Invoke(shortcut, "TargetPath", BindingFlags.SetProperty, exe);
            Invoke(shortcut, "Arguments", BindingFlags.SetProperty, arguments);
            Invoke(shortcut, "WorkingDirectory", BindingFlags.SetProperty, Path.GetDirectoryName(exe)!);
            Invoke(shortcut, "IconLocation", BindingFlags.SetProperty, exe + ",-" + (arguments.StartsWith("-mediainfo", StringComparison.OrdinalIgnoreCase) ? 109 : icon));
            Invoke(shortcut, "Save", BindingFlags.InvokeMethod);
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
    private static void NotifyShell() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
}


