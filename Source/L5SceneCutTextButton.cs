using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Shape = System.Windows.Shapes.Shape;
using Microsoft.Win32;

namespace DDVT.Toolset;

/// <summary>Loads a plain-text list of scene-cut frame numbers for one monitor.</summary>
internal sealed class L5SceneCutTextButton : Button
{
    private readonly Action<long[]> _loaded;
    private readonly System.Windows.Shapes.Path _icon;
    private long[] _frames = [];
    internal bool HadInitialZero { get; private set; }

    internal L5SceneCutTextButton(Action<long[]> loaded)
    {
        _loaded = loaded;
        Width = Height = 40;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 0, 8, 8);
        AllowDrop = true;
        Style = L5EditorWindow.CreateMonitorIconButtonStyle();
        Cursor = System.Windows.Input.Cursors.Hand;
        ToolTip = T("Load scene cuts from a text file.");
        _icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 5,2 H 15 L 21,8 V 22 H 5 Z M 15,2 V 8 H 21 M 8,12 H 18 M 8,16 H 18 M 8,19 H 15"),
            StrokeThickness = 1.7, Stretch = Stretch.Uniform, Width = 19, Height = 20
        };
        _icon.Stroke = Brushes.White;
        _icon.StrokeStartLineCap = PenLineCap.Round;
        _icon.StrokeEndLineCap = PenLineCap.Round;
        _icon.StrokeLineJoin = PenLineJoin.Round;
        var outline = new System.Windows.Shapes.Path
        {
            Data = _icon.Data, Stroke = Brushes.Black, StrokeThickness = 4,
            Stretch = Stretch.Uniform, Width = 19, Height = 20,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        var iconLayer = new Grid { Width = 24, Height = 24 };
        iconLayer.Children.Add(outline);
        iconLayer.Children.Add(_icon);
        Content = iconLayer;

        Click += (_, _) => ChooseFile();
        PreviewDragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) &&
                e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files &&
                string.Equals(Path.GetExtension(files[0]), ".txt", StringComparison.OrdinalIgnoreCase)
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        PreviewDrop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files)
                LoadFile(files[0]);
            e.Handled = true;
        };
        Unloaded += (_, _) => BeginAnimation(OpacityProperty, null);
        Loaded += (_, _) => UpdatePulse();
    }

    private void ChooseFile()
    {
        var dialog = new OpenFileDialog { Filter = T("Text files") + "|*.txt", DefaultExt = ".txt", CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) LoadFile(dialog.FileName);
    }

    private void LoadFile(string path)
    {
        try
        {
            if (!string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            string text = File.ReadAllText(path);
            if (!Regex.IsMatch(text, @"^\s*\d+(?:[\s,;]+\d+)*\s*$", RegexOptions.CultureInvariant))
                throw new InvalidDataException();
            var frames = Regex.Matches(text, @"\d+").Select(m =>
                long.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
            bool hadInitialZero = frames.Count > 0 && frames[0] == 0;
            if (hadInitialZero) frames.RemoveAt(0);
            if (frames.Count == 0 || frames.Any(f => f <= 0) ||
                frames.Zip(frames.Skip(1), (a, b) => b > a).Any(inOrder => !inOrder))
                throw new InvalidDataException();
            _frames = frames.ToArray();
            HadInitialZero = hadInitialZero;
            _loaded(_frames);
            ToolTip = Path.GetFileName(path) + " · " + T("Scene cuts");
            UpdatePulse();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            ToolMessageDialog.Show(Window.GetWindow(this), T("The scene-cut text file is invalid. Use ascending frame numbers, one per line."),
                T("Scene cuts"), ToolMessageKind.Warning);
        }
    }

    internal void Reset()
    {
        _frames = [];
        HadInitialZero = false;
        ToolTip = T("Load scene cuts from a text file.");
        UpdatePulse();
    }

    private void UpdatePulse()
    {
        if (_frames.Length > 0) _icon.SetResourceReference(Shape.StrokeProperty, "SuccessText");
        else _icon.Stroke = Brushes.White;
        BeginAnimation(OpacityProperty, _frames.Length > 0 && IsLoaded
            ? new DoubleAnimation(1, .55, TimeSpan.FromMilliseconds(850))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }
}
