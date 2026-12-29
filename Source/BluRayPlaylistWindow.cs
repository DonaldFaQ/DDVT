using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

internal sealed class BluRayPlaylistWindow : Window
{
    private sealed record Choice(BluRayPlaylist Playlist)
    {
        public override string ToString() => $"{Playlist.Name}   ·   {(int)Playlist.Duration.TotalHours:00}:{Playlist.Duration.Minutes:00}:{Playlist.Duration.Seconds:00}";
    }
    private readonly ListBox _list;
    internal BluRayPlaylist? Selected => (_list.SelectedItem as Choice)?.Playlist;

    internal BluRayPlaylistWindow(Window owner, IReadOnlyList<BluRayPlaylist> playlists)
    {
        Owner = owner;
        Title = T("Select Blu-ray playlist");
        AdaptiveWindowSizing.Initialize(this);
        Width = MinWidth = MaxWidth = 500;
        Height = MinHeight = MaxHeight = 340;
        ResizeMode = ResizeMode.NoResize;
        Icon = owner.Icon;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Panel");
        Foreground = (Brush)Application.Current.FindResource("TextMain");
        ShowInTaskbar = false;
        var layout = new DockPanel { Margin = new Thickness(18) };
        Content = layout;
        var heading = new TextBlock { Text = T("Select Blu-ray playlist"), FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,0,0,12) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        DockPanel.SetDock(heading, Dock.Top);
        layout.Children.Add(heading);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,12,0,0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(buttons);
        var cancel = new Button { Content = T("Cancel"), Width = 140, Height = 40, Margin = new Thickness(0,0,10,0), IsCancel = true };
        var ok = new Button { Content = T("OK"), Width = 110, Height = 40, IsDefault = true };
        ok.Click += (_, _) => { if (Selected is not null) DialogResult = true; };
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        _list = new ListBox { ItemsSource = playlists.Select(p => new Choice(p)).ToArray(), SelectedIndex = 0 };
        _list.Padding = new Thickness(8);
        _list.BorderThickness = new Thickness(1);
        _list.SetResourceReference(Control.BackgroundProperty, "PaletteDropdownSurfaceWindow");
        _list.SetResourceReference(Control.ForegroundProperty, "TextMain");
        _list.SetResourceReference(Control.BorderBrushProperty, "PaletteDropdownBorderDefault");
        var itemStyle = new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 8, 10, 8)));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Application.Current.FindResource("TextMain")));
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, Application.Current.FindResource("PaletteButtonHoverBackground")));
        selected.Setters.Add(new Setter(Control.ForegroundProperty, Application.Current.FindResource("TextMain")));
        itemStyle.Triggers.Add(selected);
        _list.ItemContainerStyle = itemStyle;
        _list.MouseDoubleClick += (_, _) => { if (Selected is not null) DialogResult = true; };
        layout.Children.Add(_list);
    }
}