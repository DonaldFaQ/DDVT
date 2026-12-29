using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private Action AddSessionTempCacheOptions(Panel group)
    {
        string help = T("Keep completed temporary extractions for this session and reuse them across modules. Oldest unused files are removed when the limit is reached or disk space is low. The cache is cleared when DDVT closes.");
        var toggle = new ToggleButton
        {
            Style = (Style)FindResource("Rocker"),
            Content = T("Keep temporary files for a session"),
            IsChecked = ProcessingSettings.TempCacheEnabled,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 10, 0, 0),
            ToolTip = new ToolTip { Content = new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, MaxWidth = 430 } }
        };
        ToolTipService.SetShowDuration(toggle, 30000);
        var title = new TextBlock { Text = T("Session temporary storage limit"), ToolTip = help };
        var value = new TextBlock { MinWidth = 70, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, ToolTip = help };
        var slider = new Slider { Style = (Style)FindResource("DdvtSlider"), Minimum = 100, Maximum = 1000,
            TickFrequency = 100, SmallChange = 100, LargeChange = 100, IsSnapToTickEnabled = true, ToolTip = help };
        var row = new DockPanel();
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(slider);
        var panel = new StackPanel { Margin = new Thickness(10, 10, 10, 0) };
        panel.Children.Add(title);
        panel.Children.Add(row);
        bool refreshing = false;
        void Refresh()
        {
            refreshing = true;
            int maximum = Math.Min(1000, SessionExtractionCache.MaximumGb() / 100 * 100);
            slider.Maximum = Math.Max(100, maximum);
            slider.Value = Math.Clamp(ProcessingSettings.TempCacheGb, 100, (int)slider.Maximum);
            value.Text = maximum < 100 ? "N/A" : ((int)slider.Value).ToString() + " GB";
            panel.Visibility = toggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            panel.IsEnabled = maximum >= 100;
            refreshing = false;
        }
        slider.ValueChanged += (_, e) =>
        {
            if (refreshing) return;
            int gb = (int)e.NewValue;
            value.Text = gb + " GB";
            SaveOption("TempCacheGb", gb);
            SessionExtractionCache.ApplySettings();
        };
        BindOptionToggle(toggle, "TempCacheEnabled");
        toggle.Checked += (_, _) => { Refresh(); SessionExtractionCache.ApplySettings(); };
        toggle.Unchecked += (_, _) => { Refresh(); SessionExtractionCache.ApplySettings(); };
        group.Children.Add(toggle);
        group.Children.Add(panel);
        Refresh();
        return Refresh;
    }
}
