using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private string? DisplayedBluRaySource()
    {
        if (InputPath is null || string.IsNullOrWhiteSpace(InputPath.Text)) return null;
        try { return Core.Analysis.BluRayPlaylists.GetSelection(InputPath.Text.Trim())?.Source; }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }

    private void UpdateSourcePathDisplay()
    {
        if (InputPath is null || SourceInputDisplay is null) return;
        string? source = DisplayedBluRaySource();
        if (source is not null)
        {
            SourceInputDisplay.Text = source;
            SourceInputDisplay.Visibility = Visibility.Visible;
            InputPath.Foreground = System.Windows.Media.Brushes.Transparent;
        }
        else
        {
            SourceInputDisplay.Text = string.Empty;
            SourceInputDisplay.Visibility = Visibility.Collapsed;
            InputPath.SetResourceReference(Control.ForegroundProperty, "TextMain");
        }
    }

    private void InputPath_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (DisplayedBluRaySource() is not null) InputPath.SelectAll();
    }

    private void InputPath_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DisplayedBluRaySource() is not null && e.Key is Key.Back or Key.Delete)
            InputPath.SelectAll();
    }

    private void InputPath_PreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DisplayedBluRaySource() is not { } source) return;
        if (e.Command == ApplicationCommands.Copy || e.Command == ApplicationCommands.Cut)
        {
            try { Clipboard.SetText(source); }
            catch (System.Runtime.InteropServices.ExternalException) { return; }
            if (e.Command == ApplicationCommands.Cut) InputPath.Clear();
            e.Handled = true;
        }
        else if (e.Command == ApplicationCommands.Paste) InputPath.SelectAll();
    }
}
