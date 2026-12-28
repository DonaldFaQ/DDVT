using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void OpenLicenseClick(object sender, RoutedEventArgs e)
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("DDVT.GPLv3.txt")
            ?? throw new InvalidOperationException(T("GPLv3 resource missing."));
        using var reader = new StreamReader(stream);
        var text = new TextBox
        {
            Style = null,
            Height = double.NaN,
            VerticalContentAlignment = VerticalAlignment.Top,
            Text = reader.ReadToEnd(),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 18,
            Padding = new Thickness(14),
            Background = (Brush)FindResource("Panel"),
            Foreground = (Brush)FindResource("TextMain"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var close = new Button { Content = T("OK"), ToolTip = OptionTooltips.Text("DialogOk"), MinWidth = 100, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, IsCancel = true };
        var layout = new DockPanel { Margin = new Thickness(20, 10, 20, 10) };
        DockPanel.SetDock(close, Dock.Bottom);
        layout.Children.Add(close);
        layout.Children.Add(text);
        var window = new Window
        {
            Owner = this, Title = T("GNU General Public License v3"),
            Width = 1200, Height = 900, MinWidth = 700, MinHeight = 450,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("Bg"), Content = layout
        };
        window.MaxHeight = SystemParameters.WorkArea.Height;
        window.MaxWidth = SystemParameters.WorkArea.Width;
        window.ShowDialog();
    }
}
