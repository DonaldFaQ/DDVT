using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

internal sealed class UpdateProgressWindow : Window, IProgress<UpdateProgress>
{
    private readonly TextBlock _message;
    private readonly TextBlock _amount;
    private readonly TextBlock _percent;
    private readonly ProgressBar _bar;
    private bool _allowClose;

    internal UpdateProgressWindow(Window owner, string tool)
    {
        Owner = owner;
        Title = "DDVT Toolset";
        AdaptiveWindowSizing.InitializeDialog(this);
        if (owner.ActualWidth > 0) Width = Math.Min(MaxWidth, owner.ActualWidth * 0.45);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("Panel");
        Foreground = (Brush)Application.Current.FindResource("TextMain");
        var accent = (Brush)Application.Current.FindResource("Accent");
        var muted = (Brush)Application.Current.FindResource("TextMuted");
        var stack = new StackPanel { Margin = new Thickness(24) };
        Content = stack;
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(new TextBlock { Text = "↓", FontSize = 32, Foreground = accent,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,15,0) });
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = T("Tool is being updated"), FontSize = 23, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(new TextBlock { Text = tool, Foreground = muted, FontSize = 14 });
        heading.Children.Add(titles);
        stack.Children.Add(heading);
        _message = new TextBlock { Text = T("Downloading the new version …"), Margin = new Thickness(0,22,0,14) };
        stack.Children.Add(_message);
        _bar = new StatusProgressBar { Visibility = Visibility.Visible, Style = (Style)Application.Current.FindResource("DdvtScanProgress"), Height = 18, Minimum = 0, Maximum = 100, IsIndeterminate = true,
             };
        stack.Children.Add(_bar);
        var details = new DockPanel { Margin = new Thickness(0,8,0,0) };
        _percent = new TextBlock { FontWeight = FontWeights.SemiBold };
        _percent.SetResourceReference(TextBlock.ForegroundProperty, "PaletteProgressFill");
        DockPanel.SetDock(_percent, Dock.Right);
        details.Children.Add(_percent);
        _amount = new TextBlock { Foreground = muted, FontSize = 13 };
        details.Children.Add(_amount);
        stack.Children.Add(details);
        Closing += (_, e) => { if (!_allowClose) e.Cancel = true; };
    }

    public void Report(UpdateProgress value)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Report(value)); return; }
        if (_allowClose) return;
        if (value.Building)
        {
            _message.Text = T("Compiling static MP4Box executable …");
            _bar.IsIndeterminate = value.Total is null or <= 0;
            if (value.Total is > 0)
            {
                double percent = Math.Clamp(100.0 * value.Received / value.Total.Value, 0, 100);
                _bar.Value = percent;
                _percent.Text = $"{percent:F0} %";
            }
            else _percent.Text = "";
            _amount.Text = "";
            return;
        }
        if (value.Installing && !value.Extracting)
        {
            _message.Text = T("Extracting and installing files …");
            _bar.IsIndeterminate = true;
            _percent.Text = "";
            _amount.Text = T("Installation in progress …");
            return;
        }
        _message.Text = value.Extracting ? T("Extracting files …") : T("Downloading the new version …");
        if (value.Total is > 0)
        {
            double percent = Math.Clamp(100.0 * value.Received / value.Total.Value, 0, 100);
            _bar.IsIndeterminate = false;
            _bar.Value = percent;
            _percent.Text = $"{percent:F0} %";
            _amount.Text = $"{value.Received / 1048576.0:F1} MB / {value.Total.Value / 1048576.0:F1} MB";
        }
        else
        {
            _bar.IsIndeterminate = true;
            _amount.Text = value.Extracting ? T("Extracting files …") : T("Downloading …");
        }
    }

    internal void Finish() { _allowClose = true; Close(); }
}

public partial class MainWindow
{
    private async Task RunUpdateWithProgressAsync(string tool, Func<IProgress<UpdateProgress>, Task> operation)
    {
        var window = new UpdateProgressWindow(this, tool);
        window.Show();
        try
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            await operation(window);
            _ = CheckToolUpdatesAsync();
        }
        finally { window.Finish(); }
    }
}
