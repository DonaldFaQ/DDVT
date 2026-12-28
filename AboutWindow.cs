using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DDVT.Toolset;

internal sealed class AboutWindow : Window
{
    private const string ProjectUrl = "https://github.com/" + DdvtReleaseUpdater.Repository;
    private readonly List<KeyValuePair<string, string>> _details = new();

    internal AboutWindow(Window owner, Action openLicense)
    {
        Owner = owner;
        Title = DdvtWindowTitle.Brand;
        Icon = owner.Icon;
        Width = Math.Min(700, SystemParameters.WorkArea.Width * .9);
        Height = Math.Min(700, SystemParameters.WorkArea.Height * .9);
        MinWidth = 440;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "TextMain");

        var root = new DockPanel { Margin = new Thickness(14) };
        var actions = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var copy = new Button { Content = T("Copy to clipboard"), Padding = new Thickness(12, 0, 12, 0), HorizontalAlignment = HorizontalAlignment.Left };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText("DDVT-Toolset\n" + string.Join(Environment.NewLine, _details.Select(p => p.Key + ": " + p.Value))); }
            catch (System.Runtime.InteropServices.COMException) { }
        };
        var close = new Button { Content = T("OK"), MinWidth = 90, IsCancel = true, IsDefault = true };
        Grid.SetColumn(close, 1);
        actions.Children.Add(copy); actions.Children.Add(close);
        DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);

        var body = new StackPanel();
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        root.Children.Add(scroll);
        string version = DdvtVersion.Display;
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        if (Icon is not null)
        {
            var logo = new Image { Source = Icon, Width = 48, Height = 48, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(logo, Dock.Left); header.Children.Add(logo);
        }
        var intro = new StackPanel();
        intro.Children.Add(new TextBlock { Text = "DDVT-Toolset " + version, FontSize = 23, FontWeight = FontWeights.SemiBold });
        intro.Children.Add(new TextBlock { Text = "DonaldFaQ / TeamQfG", Margin = new Thickness(0, 2, 0, 0) });
        var link = new Hyperlink(new Run(T("Project website"))) { NavigateUri = new Uri(ProjectUrl) };
        link.RequestNavigate += (_, e) =>
        {
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            e.Handled = true;
        };
        var linkText = new TextBlock(); linkText.Inlines.Add(link); intro.Children.Add(linkText);
        header.Children.Add(intro); body.Children.Add(header);

        var versionRows = new[]
        {
            new KeyValuePair<string, string>(T("Version"), version),
            new KeyValuePair<string, string>(T("Application framework"), RuntimeInformation.FrameworkDescription),
            new KeyValuePair<string, string>(T("Target framework"), AppContext.TargetFrameworkName ?? "net11.0-windows"),
            new KeyValuePair<string, string>(T("User interface"), "WPF"),
            new KeyValuePair<string, string>(T("License"), "GNU GPLv3")
        };
        var versionPanel = AddSection(body, T("Version information"));
        AddRows(versionPanel, versionRows);
        var license = new Button { Content = T("License information"), Padding = new Thickness(10, 0, 10, 0),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        license.Click += (_, _) => openLicense(); versionPanel.Children.Add(license);

        var system = AddSection(body, T("System information"));
        AddRows(system, new[]
        {
            new KeyValuePair<string, string>(T("Operating system"), RuntimeInformation.OSDescription),
            new KeyValuePair<string, string>(T("System architecture"), RuntimeInformation.OSArchitecture.ToString()),
            new KeyValuePair<string, string>(T("Process architecture"), RuntimeInformation.ProcessArchitecture.ToString()),
            new KeyValuePair<string, string>(T("Settings file"), Path.Combine(Core.Settings.AppSettings.ExecutableDirectory, "DDVT-Toolset.settings"))
        });
        var changelog = AddSection(body, T("Changelog"));
        string changelogPath = Path.Combine(Core.Settings.AppSettings.ExecutableDirectory, "tools", "changelog.txt");
        string changelogText;
        try { changelogText = File.ReadAllText(changelogPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { changelogText = T("Changelog unavailable."); }
        changelog.Children.Add(new TextBlock { Text = changelogText, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0) });
        Content = root;
    }

    private static StackPanel AddSection(Panel parent, string title)
    {
        var section = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 10) };
        section.SetResourceReference(Border.BackgroundProperty, "ThemeBrush_0A1D2E");
        section.SetResourceReference(Border.BorderBrushProperty, "ThemeBrush_285369");
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        var content = new StackPanel(); stack.Children.Add(content); section.Child = stack; parent.Children.Add(section);
        return content;
    }

    private void AddRows(Panel parent, IEnumerable<KeyValuePair<string, string>> fields)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0;
        foreach (var field in fields)
        {
            _details.Add(field);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = field.Key, Margin = new Thickness(0, 2, 14, 2) };
            var value = new TextBlock { Text = field.Value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            Grid.SetRow(label, row); Grid.SetRow(value, row); Grid.SetColumn(value, 1);
            grid.Children.Add(label); grid.Children.Add(value); row++;
        }
        parent.Children.Add(grid);
    }
}
