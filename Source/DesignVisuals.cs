using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private static readonly Dictionary<string, string> DesignPaths = new()
    {
        ["Home"] = "M 3,10 L 12,3 21,10 21,20 20,21 15,21 15,13 9,13 9,21 4,21 3,20 Z",
        ["Options"] = "M 9,3 L 10,2 14,2 15,5 18,6 20,5 22,9 20,11 20,14 22,16 20,20 17,19 15,20 14,23 10,23 9,20 6,19 4,20 2,16 4,14 4,11 2,9 4,5 7,6 Z M 12,9 A 3,3 0 1 1 11.99,9 Z",
        ["Logs"] = "M 7,3 L 17,3 19,5 19,19 17,21 7,21 5,19 5,5 Z M 9,8 L 15,8 M 9,12 L 15,12 M 9,16 L 13,16",
        ["Help"] = "M 12,3 A 9,9 0 1 1 11.99,3 Z M 9,9 C 9,5 16,5 16,9 C 16,12 12,12 12,15 M 12,18 L 12,18.1",
        ["About"] = "M 12,3 A 9,9 0 1 1 11.99,3 Z M 12,11 L 12,16 M 12,7 L 12,7.1",
        ["Logo"] = "M 12,4 L 45,8 38,44 5,40 Z M 19,5 L 12,41 M 37,7 L 30,43 M 10,12 L 17,13 M 9,20 L 15,21 M 7,28 L 14,29 M 36,16 L 43,17 M 34,25 L 41,26 M 32,34 L 40,35 M 21,15 L 32,24 18,32 Z",
    };

    private static readonly HashSet<string> ModuleIconKeys = new()
    {
        "Hybrid", "Demuxer", "Injector", "Generator", "Remover", "MediaInfo", "MKVtoMP4"
    };

    private static FrameworkElement DesignIcon(string key, double size)
    {
if (ModuleIconKeys.Contains(key))
            return new DdvtModuleIcon
            {
                Kind = key, Width = size, Height = size,
                Foreground = (Brush)Application.Current.FindResource("TextMain")
            };
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(DesignPaths[key]),
            Stroke = (Brush)Application.Current.FindResource("TextMain"),
            StrokeThickness = key == "Logo" ? 2.8 : 1.8,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = key == "Logo" ? 48 : 24, Height = key == "Logo" ? 48 : 24, Stretch = Stretch.Uniform
        };
        return new Viewbox { Width = size, Height = size, Child = path };
    }

    private void ApplyDesignVisuals()
    {
        var navigation = new (Button Button, string Key, string Label)[]
        {
            (NavHome, "Home", "Home"), (NavHybrid, "Hybrid", "Hybrid"),
            (NavDemuxer, "Demuxer", "Demuxer"), (NavInjector, "Injector", "Injector"),
            (NavGenerator, "Generator", "Generator"), (NavRemover, "Remover", "Remover"),
            (NavMediaInfo, "MediaInfo", "MediaInfo"),
            (NavMKVtoMP4, "MKVtoMP4", "MKV to MP4"), (NavOptions, "Options", "Options"),
            (NavLogs, "Logs", "Logs"), (NavHelp, "Help", "Help"), (NavAbout, "About", "About")
        };
        foreach (var (button, key, label) in navigation)
        {
            if (button == NavOptions)
            {
                NavOptionsIconHost.Content = DesignIcon(key, 25);
                NavOptionsLabel.Text = T(label);
                continue;
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            row.Children.Add(DesignIcon(key, 25));
            row.Children.Add(new TextBlock { Text = T(label), Margin = new Thickness(15,0,0,0), VerticalAlignment = VerticalAlignment.Center });
            button.Content = row;
        }
        void Visit(DependencyObject node)
        {
            if (node is Button button && button.Tag is string key && (DesignPaths.ContainsKey(key) || ModuleIconKeys.Contains(key))
                && button.Content is Grid grid)
            {
                foreach (var child in grid.Children)
                    if (child is Border border && Grid.GetColumn(border) == 0)
                    { border.Child = DesignIcon(key, 46); break; }
            }
            if (node is FrameworkElement element)
                foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().ToArray())
                    Visit(child);
        }
        Visit(HomePanel);
        WelcomeTitle.Inlines.Clear();
        WelcomeTitle.Inlines.Add(new System.Windows.Documents.Run(T("Welcome to") + " ") { Foreground = (Brush)FindResource("TextMain") });
        WelcomeTitle.Inlines.Add(new System.Windows.Documents.Run("DDVT Toolset") { Foreground = (Brush)FindResource("Accent") });
    }
}
