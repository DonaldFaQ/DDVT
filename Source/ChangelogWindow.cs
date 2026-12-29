using System.Windows;
using System.Windows.Controls;
using static DDVT.Toolset.Core.Settings.LanguageCatalog;

namespace DDVT.Toolset;

internal sealed class ChangelogWindow : Window
{
    internal ChangelogWindow(Window owner)
    {
        Owner = owner;
        Title = "DDVT-Toolset — " + T("Changelog");
        Icon = owner.Icon;
        AdaptiveWindowSizing.Initialize(this);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "TextMain");

        string path = Path.Combine(Core.Settings.AppSettings.ExecutableDirectory, "tools", "changelog.txt");
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { text = T("Changelog unavailable."); }

        var root = new DockPanel { Margin = new Thickness(10) };
        var close = new Button { Content = T("Close"), IsCancel = true, MinWidth = 110, Height = 40,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(5) };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);

        var report = new TextBox { Style = (Style)FindResource("DdvtConsoleOutput"),
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(5), Padding = new Thickness(10), FontSize = 14 };
        report.SetResourceReference(BackgroundProperty, "Bg");
        report.SetResourceReference(ForegroundProperty, "TextMain");
        root.Children.Add(report);
        Content = root;
    }
}
