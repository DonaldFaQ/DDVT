using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using static DDVT.Toolset.Core.Settings.LanguageCatalog;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

internal static class GlossaryHelp
{
    internal sealed record Entry(string Key, string[] Aliases, string En, string De, string EnName, string DeName);
    internal sealed record Label(string En, string De);
    internal sealed record Source(string Name, string Url);
    internal sealed record Document(Dictionary<string, Label> Labels, Entry[] Entries, Source[] Sources);
    private static readonly Lazy<Document> Data = new(() =>
    {
        using var stream = typeof(GlossaryHelp).Assembly.GetManifestResourceStream("DDVT.Glossary.json")
            ?? throw new InvalidOperationException("Glossary resource is missing.");
        return JsonSerializer.Deserialize<Document>(stream, new JsonSerializerOptions
            { PropertyNameCaseInsensitive = true }) ?? throw new InvalidOperationException("Invalid glossary resource.");
    });

    private static Entry[] Entries => Data.Value.Entries;
    private static string LabelText(string key) => LanguageCatalog.Current.Code.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? Data.Value.Labels[key].De : Data.Value.Labels[key].En;
    internal static Entry? Resolve(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Prefer the longest complete term, e.g. HDR10+ before HDR10 or HDR.
        foreach (var item in Entries.SelectMany(e => e.Aliases.Append(e.Key).Distinct()
                     .Select(alias => (Entry: e, Alias: alias))).OrderByDescending(x => x.Alias.Length))
        {
            if (Regex.IsMatch(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(item.Alias) +
                @"(?![\p{L}\p{N}+])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return item.Entry;
        }
        if (Regex.IsMatch(text, @"\d\s*[x×]\s*\d")) return Entries.First(e => e.Key == "Resolution");
        if (Regex.IsMatch(text, @"^\s*\d+\s*/\s*\d+\s*$")) return Entries.First(e => e.Key == "Frame");
        return null;
    }

    internal static FrameworkElement CreateView(string? selected)
    {
        var root = new DockPanel { Margin = new Thickness(10) };
        var heading = new TextBlock { Text = LabelText("heading"), FontSize = 23,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,0,0,10) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "HeadingText");
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);
        var search = new TextBox { Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("TextMain"), Margin = new Thickness(0,0,0,10), ToolTip = LabelText("search") };
        DockPanel.SetDock(search, Dock.Top); root.Children.Add(search);
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var list = new ListBox { DisplayMemberPath = "Key", Margin = new Thickness(0,0,10,0) };
                list.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Panel");
        list.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextMain");
        list.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "AccentDark");
        var itemStyle = new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(Control.TemplateProperty, Application.Current.FindResource("DdvtGlossaryItem")));
        itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, System.Windows.Media.Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Application.Current.FindResource("TextMain")));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 7, 10, 7)));
        itemStyle.Setters.Add(new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand));
        var selectedTrigger = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selectedTrigger.Setters.Add(new Setter(Control.BackgroundProperty, Application.Current.FindResource("HoverSurface")));
        selectedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, Application.Current.FindResource("TextMain")));
        itemStyle.Triggers.Add(selectedTrigger);
        var hoverTrigger = new Trigger { Property = ListBoxItem.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, Application.Current.FindResource("HoverSurface")));
        itemStyle.Triggers.Add(hoverTrigger);
        list.ItemContainerStyle = itemStyle;
        grid.Children.Add(list);
        var detail = new StackPanel();
        var term = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        term.SetResourceReference(TextBlock.ForegroundProperty, "HeadingText");
        detail.Children.Add(term);
        void Paragraph(string label, Func<Entry, string> value, Func<Entry?> current)
        {
            var title = new TextBlock { Text = label, Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("HeadingText"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,10,0,3) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "HeadingText");
            detail.Children.Add(title);
            var body = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 15, LineHeight = 22 };
            body.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            detail.Children.Add(body);
            list.SelectionChanged += (_, _) => body.Text = current() is Entry entry ? value(entry) : "";
        }
        Entry? Current() => list.SelectedItem as Entry;
        Paragraph(LabelText("enName"), e => e.EnName + Environment.NewLine + e.En, Current);
        Paragraph(LabelText("deName"), e => e.DeName + Environment.NewLine + e.De, Current);
        var sourceTitle = new TextBlock { Text = LabelText("sources"), FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0,14,0,5) };
        detail.Children.Add(sourceTitle);
        foreach (var source in Data.Value.Sources)
        {
            var link = new Hyperlink(new Run(source.Name)) { NavigateUri = new Uri(source.Url) };
            link.RequestNavigate += (_, e) =>
            {
                try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                e.Handled = true;
            };
            link.Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("Accent");
            var line = new TextBlock { Margin = new Thickness(0,2,0,2) };
            line.Inlines.Add(link); detail.Children.Add(line);
        }
        var scroll = new ScrollViewer { Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.SetResourceReference(FrameworkElement.StyleProperty, "DdvtReportScrollViewer");
        Grid.SetColumn(scroll, 1); grid.Children.Add(scroll); root.Children.Add(grid);
        list.SelectionChanged += (_, _) => term.Text = Current()?.Key ?? "";
        void Filter()
        {
            string query = search.Text.Trim();
            list.ItemsSource = Entries.Where(e => query.Length == 0 ||
                new[] { e.Key, e.EnName, e.DeName, e.En, e.De }.Concat(e.Aliases).Any(s => s.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase).ToArray();
            list.SelectedItem = Entries.FirstOrDefault(e => e.Key == selected && list.Items.Contains(e));
            if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        return root;
    }
}
