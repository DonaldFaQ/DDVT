using System.Windows;
using System.Windows.Media;

namespace DDVT.Toolset;

internal enum ToolMessageKind { Information, Warning, Error, Question, Success }
internal enum ToolMessageButtons { Ok, YesNo }

public partial class ToolMessageWindow : Window
{
    internal ToolMessageWindow(string message, string title,
        ToolMessageKind kind, ToolMessageButtons buttons, bool overwrite = false, bool showDismissOption = false, bool commandLineHelp = false)
    {
        InitializeComponent();
        AdaptiveWindowSizing.InitializeDialog(this, commandLineHelp);
        if (!commandLineHelp)
        {
            SourceInitialized += (_, _) =>
            {
                double ownerWidth = (Owner ?? Application.Current?.MainWindow)?.ActualWidth ?? 0;
                if (ownerWidth > 0) Width = Math.Min(MaxWidth, ownerWidth * 0.45);
            };
        }
        if (commandLineHelp)
        {
            MessageScroll.MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height - 200);
            MessageText.FontFamily = new FontFamily("Consolas");
            SaveCommandsButton.Content = T("Save commands");
            SaveCommandsButton.Visibility = Visibility.Visible;
        }
        if (showDismissOption)
        {
            DismissOptionText.Text = T("Do not show this message again");
            DismissOption.Visibility = Visibility.Visible;
        }
        OkButton.ToolTip = OptionTooltips.Text("DialogOk");
        NoButton.ToolTip = OptionTooltips.Text("DialogNo");
        YesButton.ToolTip = OptionTooltips.Text("DialogYes");
        Title = $"DDVT-Toolset — {title}";
        HeadingText.Text = title;
        MessageText.Text = message;
        OkButton.Content = T("OK");
        NoButton.Content = T("No");
        YesButton.Content = T("Yes");

        switch (kind)
        {
            case ToolMessageKind.Success:
                IconText.Text = "✓";
                IconText.Foreground = (Brush)FindResource("SuccessText");
                IconBorder.BorderBrush = IconText.Foreground;
                HeadingText.Foreground = IconText.Foreground;
                break;
            case ToolMessageKind.Warning:
                IconText.Text = "⚠";
                HeadingText.Foreground = (Brush)FindResource("WarningText");
                MessageText.Foreground = (Brush)FindResource("WarningText");
                IconText.Foreground = (Brush)FindResource("WarningText");
                IconBorder.BorderBrush = IconText.Foreground;
                break;
            case ToolMessageKind.Error:
                IconText.Text = "×";
                IconText.Foreground = (Brush)FindResource("WarningText");
                HeadingText.Foreground = IconText.Foreground;
                IconBorder.BorderBrush = IconText.Foreground;
                break;
            case ToolMessageKind.Question:
                IconText.Text = "?";
                break;
            default:
                IconText.Text = "i";
                break;
        }

        if (buttons == ToolMessageButtons.YesNo)
        {
            OkButton.IsDefault = false;
            OkButton.Visibility = Visibility.Collapsed;
            NoButton.Visibility = Visibility.Visible;
            YesButton.IsDefault = !overwrite;
            if (overwrite)
            {
                YesButton.Content = T("Overwrite");
                NoButton.Content = T("Cancel");
                NoButton.IsDefault = true;
            }
            YesButton.Visibility = Visibility.Visible;
        }
    }


    private void SaveCommands_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = T("Save commands"),
            Filter = T("Text files (*.txt)") + "|*.txt",
            DefaultExt = ".txt",
            AddExtension = true,
            FileName = "DDVT Commands.txt",
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != true) return;
        if (File.Exists(dialog.FileName) && !ToolMessageDialog.Show(this,
            T("The output already exists: {0}", dialog.FileName), T("Overwrite"),
            ToolMessageKind.Question, ToolMessageButtons.YesNo, overwrite: true)) return;
        try
        {
            File.WriteAllText(dialog.FileName, MessageText.Text, new System.Text.UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ToolMessageDialog.Show(this, T("The command list could not be saved.\n\nDetails:\n{0}", ex.Message),
                T("Save failed"), ToolMessageKind.Error);
        }
    }
    internal bool DismissPermanently => DismissOption.IsChecked == true;

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void No_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void Yes_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}

internal static class ToolMessageDialog
{
    public static void ShowFolderSaveWarning(Window? owner) =>
        Show(owner,
                T("The selected folder applies to this output. It could not be saved in DDVT-Toolset.settings."),
                T("Output folder"), ToolMessageKind.Warning);

    public static bool Show(Window? owner, string message, string title, ToolMessageKind kind = ToolMessageKind.Information,
        ToolMessageButtons buttons = ToolMessageButtons.Ok, bool overwrite = false, bool commandLineHelp = false)
    {
        if (commandLineHelp)
        {
            var help = new CommandHelpWindow(message, title);
            if (owner is not null) help.Owner = owner;
            else { help.ShowInTaskbar = true; help.WindowStartupLocation = WindowStartupLocation.CenterScreen; }
            return help.ShowDialog() == true;
        }
        var dialog = new ToolMessageWindow(message, title, kind, buttons, overwrite, commandLineHelp: commandLineHelp);
        if (owner is not null) dialog.Owner = owner;
        else
        {
            dialog.ShowInTaskbar = true;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        return dialog.ShowDialog() == true;
    }
}
