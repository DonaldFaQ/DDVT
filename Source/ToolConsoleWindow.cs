using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DDVT.Toolset.Core.Processes;
using Microsoft.Win32;

namespace DDVT.Toolset;

internal sealed class ToolConsoleWindow : Window
{
    private readonly TextBox _output;
    private readonly DispatcherTimer _timer;
    private readonly TextBlock _emptyHint;
    private long _lastId;

    internal ToolConsoleWindow()
    {
        Title = T("Tool console");
        Width = 900;
        Height = 520;
        MinWidth = 480;
        MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Bg");
        var layout = new DockPanel { Margin = new Thickness(12) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,10,0,0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        layout.Children.Add(actions);
        Button ActionButton(string title, Action action)
        {
            var button = new Button { Content = T(title), MinWidth = 96, MinHeight = 34, Margin = new Thickness(8,0,0,0) };
            button.Click += (_, _) => action();
            actions.Children.Add(button);
            return button;
        }
        _output = new TextBox
        {
            Style = (Style)FindResource("DdvtConsoleOutput"),
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"), FontSize = 13, Padding = new Thickness(8),
            Background = new SolidColorBrush(Color.FromRgb(8, 20, 28)),
            Foreground = new SolidColorBrush(Color.FromRgb(198, 226, 236))
        };
        ActionButton("Copy", () =>
        {
            if (_output.Text.Length == 0) return;
            try { Clipboard.SetText(_output.Text); }
            catch (ExternalException ex) { ToolMessageDialog.Show(this, ex.Message, T("Tool console"), ToolMessageKind.Warning); }
        });
        ActionButton("Save", SaveOutput);
        ActionButton("Close", Close);
        var outputArea = new Grid();
        outputArea.Children.Add(_output);
        _emptyHint = new TextBlock { Text = T("Waiting for tool output …"), IsHitTestVisible = false,
            Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Top };
        _emptyHint.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        outputArea.Children.Add(_emptyHint);
        layout.Children.Add(outputArea);
        Content = layout;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => RefreshOutput();
        RefreshOutput();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private void RefreshOutput()
    {
        var (id, text) = ToolConsoleLog.ReadAfter(_lastId);
        _lastId = id;
        if (text.Length == 0) return;
        _emptyHint.Visibility = Visibility.Collapsed;
        bool follow = _output.VerticalOffset + _output.ViewportHeight >= _output.ExtentHeight - 2;
        _output.AppendText((_output.Text.Length == 0 ? "" : Environment.NewLine) + text);
        // Bound the visible buffer as well as the shared session buffer.
        if (_output.Text.Length > 1_000_000)
        {
            string current = _output.Text;
            int cut = current.IndexOf('\n', current.Length / 2);
            if (cut >= 0) _output.Text = current[(cut + 1)..];
        }
        if (follow) _output.ScrollToEnd();
    }

    private void SaveOutput()
    {
        var dialog = new SaveFileDialog { Filter = "Text (*.txt)|*.txt", DefaultExt = ".txt", FileName = "DDVT Tool Console.txt" };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, _output.Text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ToolMessageDialog.Show(this, T("The log could not be saved.") + Environment.NewLine + ex.Message, T("Tool console"), ToolMessageKind.Error); }
    }
}
