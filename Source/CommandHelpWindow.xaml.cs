using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

public partial class CommandHelpWindow : Window
{
    private readonly Dictionary<CommandHelpGroup, Button> _navigation = new();

    internal CommandHelpWindow(string message, string title)
    {
        InitializeComponent();
        AdaptiveWindowSizing.Initialize(this);
        Title = "DDVT-Toolset — " + title;
        TitleText.Text = title;
        ExampleTitle.Text = T("Example");
        SaveButton.Content = T("Save commands");
        CloseButton.Content = T("OK");
        string help = CommandLineOptions.HelpText();
        int helpStart = message.IndexOf(help, StringComparison.Ordinal);
        if (helpStart > 0)
        {
            ErrorText.Text = message[..helpStart].Trim();
            ErrorText.Visibility = Visibility.Visible;
        }
        foreach (var group in CommandHelpCatalog.Groups)
        {
            var label = new TextBlock { Text = T(group.Name), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            var button = new Button { Content = label, MinHeight = 56, Padding = new Thickness(10,8,10,8), Margin = new Thickness(0,0,0,8), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            button.SetResourceReference(StyleProperty, "NavButton");
            button.Click += (_, _) => SelectGroup(group);
            _navigation.Add(group, button);
            NavigationPanel.Children.Add(button);
        }
        SelectGroup(CommandHelpCatalog.Groups[0]);
    }

    private void SelectGroup(CommandHelpGroup group)
    {
        foreach (var (item, button) in _navigation)
        {
            bool selected = item == group;
            button.SetResourceReference(BackgroundProperty, selected ? "AccentDark" : "ClearSurface");
            button.SetResourceReference(BorderBrushProperty, selected ? "Accent" : "ClearSurface");
        }
        GroupTitle.Text = T(group.Name);
        ExampleText.Text = group.Example;
        RowsGrid.Children.Clear();
        RowsGrid.RowDefinitions.Clear();
        RowsGrid.ColumnDefinitions.Clear();
        RowsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(215) });
        RowsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        RowsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < group.Rows.Length; i++)
        {
            RowsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = group.Rows[i];
            var option = new TextBlock
            {
                Text = row.Option, FontFamily = new FontFamily("Consolas"),
                FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,6,0,6)
            };
            option.SetResourceReference(ForegroundProperty, "Accent");
            var description = new TextBlock
            {
                Text = T(row.Description), FontSize = 14, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0,6,0,6)
            };
            description.SetResourceReference(ForegroundProperty, "TextMain");
            Grid.SetRow(option, i); Grid.SetColumn(option, 0);
            Grid.SetRow(description, i); Grid.SetColumn(description, 2);
            RowsGrid.Children.Add(option); RowsGrid.Children.Add(description);
        }
        ContentScroll.ScrollToTop();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = T("Save commands"),
            Filter = T("Text files (*.txt)") + "|*.txt",
            DefaultExt = ".txt", AddExtension = true,
            FileName = "DDVT Commands.txt", OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != true) return;
        if (File.Exists(dialog.FileName) && !ToolMessageDialog.Show(this,
            T("The output already exists: {0}", dialog.FileName), T("Overwrite"),
            ToolMessageKind.Question, ToolMessageButtons.YesNo, overwrite: true)) return;
        try { File.WriteAllText(dialog.FileName, CommandHelpCatalog.Export(), new System.Text.UTF8Encoding(false)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ToolMessageDialog.Show(this, T("The command list could not be saved.\n\nDetails:\n{0}", ex.Message),
                T("Save failed"), ToolMessageKind.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
