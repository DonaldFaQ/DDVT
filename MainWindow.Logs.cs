using System.Diagnostics;
using System.ComponentModel;
using System.Windows.Input;

using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private sealed class LogEntry : INotifyPropertyChanged
    {
        public FileInfo File { get; }
        public string Name { get; }
        public bool IsDebug => Regex.IsMatch(File.Name, @"_debug(?:_\d+)?\.log$", RegexOptions.IgnoreCase);
        public DateTime Timestamp { get; }
        public string TimestampText => DateText + "  " + TimeText;
        public string DateText { get; }
        public string TimeText { get; }
        public string Modules { get; }
        public string BatchTag { get; }
        public bool IsBatch { get; }
        public bool IsToolCrash => File.Name.Contains("_Tool-Crash_", StringComparison.OrdinalIgnoreCase) || File.Name.StartsWith("crash_", StringComparison.OrdinalIgnoreCase);
        public bool IsToolError => IsToolCrash || File.Name.Contains("_Tool-Error_", StringComparison.OrdinalIgnoreCase);
        public string ToolErrorTag => DDVT.Toolset.Core.Settings.LanguageCatalog.T(IsToolCrash ? "Tool crash" : "Tool error");
        public string ToolErrorBadge => DDVT.Toolset.Core.Settings.LanguageCatalog.T(IsToolCrash ? "Crashlog" : "Error") + " · " + ToolErrorTag;
        public string DisplayModules => Modules;
        private static string? ReadBatchModule(FileInfo file)
        {
            try
            {
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                for (int i = 0; i < 16 && reader.ReadLine() is { } line; i++)
                    {
                    if (Regex.IsMatch(line, @"^BATCH:\s*REMOVER(?:\s+REMOVER)?(?:\s+BATCH PROCESSING)?\s*$", RegexOptions.IgnoreCase)) return "Remover batch processing";
                    if (Regex.IsMatch(line, @"^BATCH:\s*MKVTOMP4(?:-STAPELVERARBEITUNG| BATCH PROCESSING)\s*$", RegexOptions.IgnoreCase)) return "MKV to MP4 batch processing";
                    if (Regex.IsMatch(line, @"^BATCH:\s*HYBRID(?:\s+HYBRID)?(?:\s+BATCH PROCESSING)?\s*$", RegexOptions.IgnoreCase)) return "Hybrid batch processing";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return null;
        }
        private static string ReadModules(FileInfo file)
        {
            var modules = new List<string>();
            try
            {
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    var match = Regex.Match(line, @"^(?:║\s*)?MODULE(?:\s+\d+)?:\s*(.+?)\s*$", RegexOptions.IgnoreCase);
                    if (!match.Success) match = Regex.Match(line, @"^\s*Module\s{2,}(.+?)\s*$", RegexOptions.IgnoreCase);
                    if (!match.Success) match = Regex.Match(line, @"^── OPERATION\s+\d+\s+·\s+(.+?)\s+·", RegexOptions.IgnoreCase);
                    if (!match.Success)
                    {
                        var operation = Regex.Match(line, @"^\s*OPERATION\s+\d+\s+·\s+(.+?)\s+—\s+(.+)$", RegexOptions.IgnoreCase);
                        if (!operation.Success) continue;
                        string module = operation.Groups[1].Value;
                        if (!modules.Contains(module, StringComparer.OrdinalIgnoreCase)) modules.Add(module);
                        continue;
                    }
                    string name = match.Groups[1].Value;
                    if (!modules.Contains(name, StringComparer.OrdinalIgnoreCase)) modules.Add(name);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return string.Join(" · ", modules);
        }
        private static string SourceName(FileInfo file)
        {
            try
            {
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                for (int i = 0; i < 16 && reader.ReadLine() is { } line; i++)
                    if (Regex.Match(line, @"^\s*SOURCE\s+(?:·\s+|\s)(.+)$", RegexOptions.IgnoreCase) is { Success: true } source)
                        return Path.GetFileName(source.Groups[1].Value.Trim());
                    else if (line.StartsWith("SOURCE: ", StringComparison.Ordinal))
                        return Path.GetFileName(line[8..].Trim());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            string stem = Path.GetFileNameWithoutExtension(file.Name);
            return Regex.Replace(stem, @"^\d{4}\.\d{2}\.\d{2}_\d{2}\.\d{2}_", "");
        }
        public Brush Color { get; }
        private bool _marked;
        public event PropertyChangedEventHandler? PropertyChanged;
        public bool Marked
        {
            get => _marked;
            set
            {
                if (_marked == value) return;
                _marked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Marked)));
            }
        }
        public LogEntry(FileInfo file, bool errors, bool marked)
        {
            File = file;
            Name = SourceName(file);
            Modules = ReadModules(file);
            string? batchModule = ReadBatchModule(file);
            IsBatch = batchModule is not null;
            BatchTag = batchModule is null ? "" : DDVT.Toolset.Core.Settings.LanguageCatalog.T(batchModule).ToUpperInvariant();
            var localTime = LogTimestamp(file).ToLocalTime();
            Timestamp = localTime;
            DateText = localTime.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);
            TimeText = localTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            Marked = marked;
            var brush = (SolidColorBrush)DdvtPalette.Get(errors ? "WarningText" : "SuccessBorder");

            Color = IsToolError ? (SolidColorBrush)DdvtPalette.Get("CancelEdge") : brush;
        }
    }

    private sealed class LogLine
    {
        private static Brush Good => DdvtPalette.Get("ThemeBrush_071827");
        private static Brush Bad => DdvtPalette.Get("WarningBackground");
        public bool Error { get; }
        public string Text { get; }
        public Brush Background { get; }
        public Brush? Foreground { get; }
        public LogLine(string text, bool error, string? color = null)
        {
            Text = text; Error = error; Background = error ? Bad : Good;
            Foreground = color switch
            {
                "36" => DdvtPalette.Get("Accent"),
                "32" => DdvtPalette.Get("SuccessBorder"),
                "33" => DdvtPalette.Get("LogYellow"),
                "91" => DdvtPalette.Get("WarningText"),
                _ => null
            };
        }
    }

    private bool _logsReady;
    private List<LogEntry> _logEntries = new();
    private static readonly Regex LogError = new(
        @"^\[[^\]\r\n]+\]\s+.*\b(ERROR|FAILED|FAILURE|EXCEPTION)\b|^\s*(\[error\]|fatal error|error:|exception:|unhandled exception)|\b(exit code|exitcode)\s*[:=]?\s*-?[1-9]\d*",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private void InitializeLogs()
    {
        LogsCopy.Header = T("Copy");
        LogsCopyFile.Header = T("Copy log file");
        LogsCopyContents.Header = LogsReaderCopyContents.Header = T("Copy entire log contents");
        LogsSelectAll.Header = T("Select all");
        LogsRefresh.Content = T("Refresh");
        LogsFolder.Content = T("Open logs folder");
        LogsOpen.Content = T("Open log");
        LogsDeleteSelected.Content = T("Delete marked logs");
        LogsDeleteAll.Content = T("Delete all logs");
        LogsSearch.ToolTip = T("Search logs");
        UpdateLogHeaders();
        if (!_logsReady)
        {

            LogsList.SizeChanged += LogsList_SizeChanged;
            LogsList.PreviewMouseRightButtonDown += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject origin && FindLogAncestor<ListViewItem>(origin) is { } item)
                {
                    item.IsSelected = true;
                    item.Focus();
                }
            };
            LogsList.PreviewMouseLeftButtonDown += LogsMarquee_Down;
            LogsList.PreviewMouseMove += LogsMarquee_Move;
            LogsList.PreviewMouseLeftButtonUp += LogsMarquee_Up;
            LogsList.LostMouseCapture += LogsMarquee_LostCapture;
            _logsReady = true;
        }

        RefreshLogs();
    }

    private static DateTime LogTimestamp(FileInfo file)
    {
        if (file.Name.Length >= 16 && DateTime.TryParseExact(file.Name[..16], "yyyy.MM.dd_HH.mm",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var timestamp))
            return DateTime.SpecifyKind(timestamp, DateTimeKind.Local).ToUniversalTime();
        return file.LastWriteTimeUtc;
    }

    private static bool HasLogErrors(FileInfo file)
    {
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) != null)
                if (LogError.IsMatch(line)) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        return false;
    }

    private int _logRefreshVersion;
    private int _logPreviewVersion;

    private async void RefreshLogs()
    {
        if (!_logsReady) return;
        int version = ++_logRefreshVersion;
        string? selected = (LogsList.SelectedItem as LogEntry)?.File.FullName;
        var marked = _logEntries.Where(e => e.Marked).Select(e => e.File.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            var entries = await Task.Run(() =>
            {
                string directory = AnalysisDebugLog.LogDirectory;
                var files = Directory.Exists(directory) ? new DirectoryInfo(directory).GetFiles("*.log") : Array.Empty<FileInfo>();
                return files.OrderByDescending(f => LogTimestamp(f)).ThenByDescending(f => f.LastWriteTimeUtc)
                    .ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(f => new LogEntry(f, HasLogErrors(f), marked.Contains(f.FullName))).ToList();
            });
            if (version != _logRefreshVersion) return;
            _logEntries = entries;
            FilterLogs(selected);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (version != _logRefreshVersion) return;
            _logEntries.Clear();
            LogsList.ItemsSource = null;
            ShowLogLines(new[] { new LogLine(T("Could not read log files.\n\nDetails:\n{0}", ex.Message), true) });
        }
    }
    private string _logSort = "Date";
    private bool _logDescending = true;

    private void UpdateLogHeaders()
    {
        string Arrow(string field) => _logSort == field ? (_logDescending ? " ▼" : " ▲") : " ↕";
        LogsDateHeader.Content = T("Date") + " / " + T("Time of day") + Arrow("Date");
        LogsFileHeader.Content = T("File name") + Arrow("Name");
        LogsModuleHeader.Content = T("Modules") + Arrow("Modules");
    }

    private void LogsSort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not GridViewColumnHeader { Tag: string field }) return;
        _logDescending = _logSort == field ? !_logDescending : field == "Date";
        _logSort = field;
        UpdateLogHeaders();
        FilterLogs((LogsList.SelectedItem as LogEntry)?.File.FullName);
    }

    private void FilterLogs(string? selected)
    {
                var filtered = _logEntries.Where(e => e.Name.Contains(LogsSearch.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        IEnumerable<LogEntry> matchesSorted = _logSort switch
        {
            "Name" => _logDescending ? filtered.OrderByDescending(e => e.Name, StringComparer.CurrentCultureIgnoreCase) : filtered.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
            "Modules" => _logDescending ? filtered.OrderByDescending(e => e.Modules, StringComparer.CurrentCultureIgnoreCase) : filtered.OrderBy(e => e.Modules, StringComparer.CurrentCultureIgnoreCase),
            _ => _logDescending ? filtered.OrderByDescending(e => e.Timestamp) : filtered.OrderBy(e => e.Timestamp)
        };
        var matches = matchesSorted.ToList();
        LogsList.ItemsSource = matches;
        LogsList.SelectedItem = matches.FirstOrDefault(e => e.File.FullName == selected) ?? matches.FirstOrDefault();
        LogsOpen.IsEnabled = matches.Count > 0;
        LogsDeleteAll.IsEnabled = _logEntries.Count > 0;
        if (matches.Count == 0) ShowLogLines(new[] { new LogLine(T("No logs found."), false) });
    }

    private async void LogsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_logsReady) return;
        int version = ++_logPreviewVersion;
        LogsOpen.IsEnabled = LogsList.SelectedItem is LogEntry;
        LogsReader.Document = new FlowDocument();
        if (LogsList.SelectedItem is not LogEntry entry) return;
        try
        {
            string path = entry.File.FullName;
            var result = await Task.Run(() =>
            {
                const int characterLimit = 160000;
                const int lineLimit = 1000;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                var buffer = new char[characterLimit + 1];
                int count = 0;
                while (count < buffer.Length)
                {
                    int read = reader.Read(buffer, count, buffer.Length - count);
                    if (read == 0) break;
                    count += read;
                }
                string text = new string(buffer, 0, Math.Min(count, characterLimit));
                string[] rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                var lines = rawLines.Take(lineLimit).Select(line =>
                {
                    string? color = new[] { "91", "33", "32", "36" }.FirstOrDefault(c => line.Contains("\u001b[" + c + "m"));
                    string clean = Regex.Replace(line, @"\x1B\[[0-?]*[ -/]*[@-~]", "");
                    // Plain-text Hybrid logs retain their styling in the DDVT viewer.
                    if (color is null)
                    {
                        string trimmed = clean.TrimStart();
                        if (trimmed.StartsWith("── ", StringComparison.Ordinal))
                            color = trimmed.Contains("SKIPPED", StringComparison.Ordinal) ? "33" :
                                trimmed.Contains("FAILED", StringComparison.Ordinal) ? "91" :
                                trimmed.Contains("COMPLETED", StringComparison.Ordinal) ? "32" : "36";
                        else if (trimmed.StartsWith("TOOL CRASH", StringComparison.OrdinalIgnoreCase) ||
                                 trimmed.StartsWith("DDVT TOOLSET · TOOL CRASH", StringComparison.OrdinalIgnoreCase) ||
                                 trimmed.StartsWith("Error ", StringComparison.OrdinalIgnoreCase))
                            color = "91";
                        else if (trimmed.StartsWith("Option reset", StringComparison.OrdinalIgnoreCase) ||
                                 trimmed.StartsWith("Reason ", StringComparison.OrdinalIgnoreCase))
                            color = "33";
                        else if (trimmed.StartsWith("║PAIR ", StringComparison.Ordinal))
                            color = trimmed.Contains("SKIPPED", StringComparison.Ordinal) ? "33" :
                                trimmed.Contains("FAILED", StringComparison.Ordinal) ? "91" :
                                trimmed.Contains("COMPLETED", StringComparison.Ordinal) ? "32" : "36";
                        else if (trimmed.StartsWith("║", StringComparison.Ordinal) && trimmed.Contains("Validation failed", StringComparison.OrdinalIgnoreCase))
                            color = "33";
                        else if (trimmed.StartsWith("║", StringComparison.Ordinal) && trimmed.Contains("Error:", StringComparison.OrdinalIgnoreCase))
                            color = "91";
                        else if (trimmed.StartsWith("╔") || trimmed.StartsWith("╟") || trimmed.StartsWith("╚"))
                            color = "36";
                    }
                    return (Text: clean, Error: LogError.IsMatch(clean), Color: color);
                }).ToList();
                return (Lines: lines, Truncated: count > characterLimit || rawLines.Length > lineLimit);
            });
            if (version != _logPreviewVersion) return;
            var display = result.Lines.Select(line => new LogLine(line.Text, line.Error, line.Color)).ToList();
            if (result.Truncated) display.Add(new LogLine(T("Log preview truncated. Open the log to view the full file."), false));
            ShowLogLines(display, entry.IsToolError ? entry.ToolErrorBadge : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (version != _logPreviewVersion) return;
            ShowLogLines(new[] { new LogLine(T("Could not read log files.\n\nDetails:\n{0}", ex.Message), true) });
        }
    }
    private void ShowLogLines(IEnumerable<LogLine> lines, string? toolError = null)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(5),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13,
            Foreground = DdvtPalette.Get("TextMain")
        };
        if (toolError is not null)
        {
            var badge = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(0) };
            badge.SetResourceReference(Border.BackgroundProperty, "CancelFillBottom");
            badge.SetResourceReference(Border.BorderBrushProperty, "CancelEdge");
            badge.BorderThickness = new Thickness(1);
            var label = new TextBlock { Text = toolError, FontWeight = FontWeights.SemiBold };
            label.SetResourceReference(TextBlock.ForegroundProperty, "CancelText");
            badge.Child = label;
            document.Blocks.Add(new BlockUIContainer(badge) { Margin = new Thickness(3, 3, 3, 8) });
        }
        foreach (var line in lines)
        {
            var paragraph = new Paragraph(new Run(line.Text))
            {
                Margin = new Thickness(0),
                Padding = new Thickness(3, 1, 3, 1),
                Foreground = line.Foreground ?? (line.Error ? DdvtPalette.Get("WarningText") : document.Foreground),
                Background = line.Background
            };
            document.Blocks.Add(paragraph);
        }
        LogsReader.Document = document;
    }

    private void DeleteLogs(bool all)
    {
        var entries = _logEntries.Where(e => all || e.Marked).ToArray();
        if (entries.Length == 0)
        {
            ToolMessageDialog.Show(this, T("No logs marked."), T("Logs & Reports"));
            return;
        }
        if (!ToolMessageDialog.Show(this, T("Delete {0} log files permanently?", entries.Length),
            T("Logs & Reports"), ToolMessageKind.Warning, ToolMessageButtons.YesNo)) return;
        var errors = new List<string>();
        foreach (var entry in entries)
        {
            try { entry.File.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { errors.Add(entry.Name + ": " + ex.Message); }
        }
        RefreshLogs();
        if (errors.Count > 0)
            ToolMessageDialog.Show(this, T("Could not delete log files.") + "\n\n" + string.Join("\n", errors),
                T("Logs & Reports"), ToolMessageKind.Warning);
    }

    private static T? FindLogAncestor<T>(DependencyObject source) where T : DependencyObject
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is T found) return found;
            current = current is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    private void LogsList_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || e.NewSize.Width <= 0) return;
        FitLogsNameColumn();
    }

    private void FitLogsNameColumn()
    {
        if (LogsList.View is not GridView view || view.Columns.Count != 4 || LogsList.ActualWidth <= 0) return;
        double width = LogsList.ActualWidth - view.Columns[0].ActualWidth -
            LogsDateColumn.Width - LogsModuleColumn.Width - 26;
        if (double.IsFinite(width)) LogsNameColumn.Width = Math.Max(160, width);
    }

    private void LogsColumnGrip_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.Thumb thumb ||
            thumb.TemplatedParent is not GridViewColumnHeader { Column: { } column }) return;
        column.Width = Math.Max(70, column.ActualWidth + e.HorizontalChange);
        if (column != LogsNameColumn) FitLogsNameColumn();
        e.Handled = true;
    }

    private Point _logsDragStart;
    private bool _logsDragPending, _logsDragging;
    private readonly Dictionary<LogEntry, bool> _logsDragOriginal = new();

    private void LogsMarquee_Down(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindLogAncestor<GridViewColumnHeader>(source) is not null) return;
        _logsDragStart = e.GetPosition(LogsList);
        _logsDragPending = true;
        _logsDragging = false;
        _logsDragOriginal.Clear();
        foreach (var entry in _logEntries) _logsDragOriginal[entry] = entry.Marked;
    }

    private void LogsMarquee_Move(object sender, MouseEventArgs e)
    {
        if (!_logsDragPending || e.LeftButton != MouseButtonState.Pressed) return;
        Point current = e.GetPosition(LogsList);
        if (!_logsDragging)
        {
            if (Math.Abs(current.X - _logsDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(current.Y - _logsDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _logsDragging = true;
            Mouse.Capture(LogsList, CaptureMode.SubTree);
        }
        current.X = Math.Clamp(current.X, 0, LogsList.ActualWidth);
        current.Y = Math.Clamp(current.Y, 0, LogsList.ActualHeight);
        var area = new Rect(_logsDragStart, current);
        Canvas.SetLeft(LogsMarquee, area.Left);
        Canvas.SetTop(LogsMarquee, area.Top);
        LogsMarquee.Width = area.Width;
        LogsMarquee.Height = area.Height;
        LogsMarquee.Visibility = Visibility.Visible;
        foreach (var entry in _logsDragOriginal.Keys)
        {
            if (LogsList.ItemContainerGenerator.ContainerFromItem(entry) is not ListBoxItem item) continue;
            Rect bounds = item.TransformToAncestor(LogsList).TransformBounds(new Rect(item.RenderSize));
            bool hit = area.IntersectsWith(bounds);
            entry.Marked = _logsDragOriginal[entry] ^ hit;
        }
        e.Handled = true;
    }

    private void LogsMarquee_Up(object sender, MouseButtonEventArgs e)
    {
        bool dragged = _logsDragging;
        EndLogsMarquee();
        if (dragged) e.Handled = true;
    }

    private void LogsMarquee_LostCapture(object sender, MouseEventArgs e)
    {
        if (_logsDragging && Mouse.Captured != LogsList) EndLogsMarquee();
    }

    private void EndLogsMarquee()
    {
        _logsDragPending = _logsDragging = false;
        LogsMarquee.Visibility = Visibility.Collapsed;
        _logsDragOriginal.Clear();
        if (Mouse.Captured == LogsList) Mouse.Capture(null);
    }

    private void LogsDeleteSelected_Click(object sender, RoutedEventArgs e) => DeleteLogs(false);
    private void LogsDeleteAll_Click(object sender, RoutedEventArgs e) => DeleteLogs(true);
    private void LogsSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_logsReady) FilterLogs((LogsList.SelectedItem as LogEntry)?.File.FullName);
    }
    private void LogsCopyFile_Click(object sender, RoutedEventArgs e)
    {
        if (LogsList.SelectedItem is not LogEntry entry) return;
        try
        {
            var files = new System.Collections.Specialized.StringCollection { entry.File.FullName };
            var data = new DataObject();
            data.SetFileDropList(files);
            Clipboard.SetDataObject(data, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            ToolMessageDialog.Show(this, T("Could not copy log file.\n\nDetails:\n{0}", ex.Message), T("Logs & Reports"), ToolMessageKind.Warning);
        }
    }

    private void LogsCopyContents_Click(object sender, RoutedEventArgs e)
    {
        if (LogsList.SelectedItem is not LogEntry entry) return;
        try
        {
            using var stream = new FileStream(entry.File.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            Clipboard.SetText(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException or ArgumentException)
        {
            ToolMessageDialog.Show(this, T("Could not copy log contents.\n\nDetails:\n{0}", ex.Message), T("Logs & Reports"), ToolMessageKind.Warning);
        }
    }
    private void LogsRefresh_Click(object sender, RoutedEventArgs e) => RefreshLogs();
    private void LogsFolder_Click(object sender, RoutedEventArgs e) => OpenLogPath(AnalysisDebugLog.LogDirectory, true);
    private void LogsOpen_Click(object sender, RoutedEventArgs e)
    {
        if (LogsList.SelectedItem is LogEntry entry) OpenLogPath(entry.File.FullName, false);
    }
    private void OpenLogPath(string path, bool directory)
    {
        try
        {
            if (directory) Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ToolMessageDialog.Show(this, T("Could not open log path.\n\nDetails:\n{0}", ex.Message), T("Logs & Reports"), ToolMessageKind.Warning);
        }
    }
}
