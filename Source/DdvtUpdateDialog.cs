using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

internal sealed class DdvtUpdateDialog : Window
{
    internal DdvtUpdateDialog(Window owner, string installed, string available, bool simulation)
    {
        Owner = owner;
        Title = "DDVT Toolset";
        AdaptiveWindowSizing.InitializeDialog(this);
        if (owner.ActualWidth > 0) Width = Math.Min(MaxWidth, owner.ActualWidth * 0.45);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("Bg");
        Foreground = (Brush)Application.Current.FindResource("TextMain");
        var accent = (Brush)Application.Current.FindResource("Accent");
        var muted = (Brush)Application.Current.FindResource("TextMuted");
        var panel = new Border { Margin = new Thickness(8), Padding = new Thickness(22),
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1.5),
            Background = (Brush)Application.Current.FindResource("Panel"),
            BorderBrush = (Brush)Application.Current.FindResource("AccentDark") };
        Content = panel;
        var stack = new StackPanel();
        panel.Child = stack;
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock { Text = "↓", FontSize = 29, Foreground = accent,
            Margin = new Thickness(0,0,13,0), VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(new TextBlock { Text = T("DDVT update available"), FontSize = 22,
            FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(header);
        stack.Children.Add(new TextBlock { Text = T("A new version of DDVT-Toolset is available."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,14,0,14) });
        var versions = new Border { Padding = new Thickness(12,9,12,9), CornerRadius = new CornerRadius(8),
            Background = (Brush)Application.Current.FindResource("Panel2") };
        var row = new DockPanel();
        versions.Child = row;
        var latest = new TextBlock { Text = T("New") + "  " + available,
            Foreground = DdvtPalette.Get("WarningText"), FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(latest, Dock.Right);
        row.Children.Add(latest);
        row.Children.Add(new TextBlock { Text = T("Installed") + "  " + installed, Foreground = muted });
        stack.Children.Add(versions);
        if (simulation) stack.Children.Add(new TextBlock { Text = T("Update simulation"), Foreground = muted,
            FontSize = 12, Margin = new Thickness(0,8,0,0) });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0,18,0,0) };
        var later = new Button { Content = T("Later"), MinWidth = 100, IsCancel = true, Margin = new Thickness(0,0,10,0) };
        var download = new Button { Content = T("Download"), MinWidth = 110, IsDefault = true,
            FontWeight = FontWeights.SemiBold, Background = accent, Foreground = (Brush)Application.Current.FindResource("Bg") };
        later.Click += (_, _) => DialogResult = false;
        download.Click += (_, _) => DialogResult = true;
        actions.Children.Add(later); actions.Children.Add(download);
        stack.Children.Add(actions);
    }
}
