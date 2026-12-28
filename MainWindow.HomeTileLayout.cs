using DDVT.Toolset.Core.Settings;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private readonly Dictionary<string, Button> _homeTileButtons = new(StringComparer.Ordinal);
    private Button? _tileDragSource;
    private Point _tileDragStart;
    private Popup? _tileGhost;
    private bool _tileDragging;
    private bool _tileDragFromTile;
    private string? _draggedTileKey;
    private string[] _tileOriginalOrder = [];

    private Dictionary<Button, string> HomeNavigationButtons() => new()
    {
        [NavHybrid] = "Hybrid", [NavDemuxer] = "Demuxer", [NavInjector] = "Injector",
        [NavGenerator] = "Generator", [NavRemover] = "Remover", [NavMKVtoMP4] = "MKVtoMP4",
        [NavMediaInfo] = "MediaInfo", [NavOptions] = "Options", [NavLogs] = "Logs", [NavAbout] = "About"
    };

    private void LocalizeExtraHomeTiles()
    {
        LabelTileLogs.Text = T("Logs");
        TileLogsDesc.Text = T("Inspect session logs and manage saved log files.");
        LabelTileAbout.Text = T("About");
        TileAboutDesc.Text = T("About DDVT-Toolset");
    }

    private void InitializeHomeTileLayout()
    {
        InitializeNavigationOrder();
        foreach (Button button in HomeTiles.Children.OfType<Button>())
            if (button.Tag is string key) _homeTileButtons[key] = button;
        string[] initial = ["Hybrid", "Injector", "Demuxer", "Remover", "Generator", "MKVtoMP4", "MediaInfo", "Logs", "Options"];
        string? saved = AppSettings.LoadModule("Options")["HomeTileOrder"]?.ToString();
        var order = saved is null || saved == "Hybrid|Injector|Demuxer|Remover|Generator|MKVtoMP4|MediaInfo|Logs" ? initial : saved.Split('|', StringSplitOptions.RemoveEmptyEntries);
        SetHomeTileOrder(order.Where(_homeTileButtons.ContainsKey).Distinct(StringComparer.Ordinal));
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (_tileDragging) return;
            _tileDragSource = FindHomeDragButton(e.OriginalSource as DependencyObject);
            _tileDragStart = e.GetPosition(this);
        };
        PreviewMouseMove += StartHomeTileDrag;
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            _tileDragSource = null;
            if (_navigationDragging) { FinishNavigationDrag(e.GetPosition(this), true); e.Handled = true; return; }
            if (!_tileDragging) return;
            Point p = e.GetPosition(this);
            FinishHomeTileDrag(p, true);
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (_navigationDragging && e.Key == Key.Escape) { FinishNavigationDrag(default, false); e.Handled = true; return; }
            if (_tileDragging && e.Key == Key.Escape)
            {
                FinishHomeTileDrag(default, false);
                e.Handled = true;
            }
        };
        LostMouseCapture += (_, _) =>
        {
            if (_navigationDragging && Mouse.Captured != this) FinishNavigationDrag(default, false);
            if (_tileDragging && Mouse.Captured != this) FinishHomeTileDrag(default, false);
        };
        Deactivated += (_, _) => { if (_navigationDragging) FinishNavigationDrag(default, false); if (_tileDragging) FinishHomeTileDrag(default, false); };
    }

    private void SetHomeTileOrder(IEnumerable<string> keys)
    {
        string[] order = keys.ToArray();
        HomeTiles.Children.Clear();
        foreach (string key in order)
            if (_homeTileButtons.TryGetValue(key, out Button? button)) HomeTiles.Children.Add(button);
    }

    private string[] CurrentHomeTileOrder() => HomeTiles.Children.OfType<Button>()
        .Select(b => b.Tag as string).Where(k => k is not null).Cast<string>().ToArray();

    private Button? FindHomeDragButton(DependencyObject? element)
    {
        while (element is not null && element != this)
        {
            if (element == NavAbout) return null;
            if (element is Button button && button != NavAbout &&
                (_homeTileButtons.Values.Contains(button) || HomeNavigationButtons().ContainsKey(button)))
                return button;
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return null;
    }

    private bool HomePointInside(FrameworkElement element, Point p)
    {
        if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0) return false;
        Point local = TranslatePoint(p, element);
        return new Rect(0, 0, element.ActualWidth, element.ActualHeight).Contains(local);
    }

    private void StartHomeTileDrag(object sender, MouseEventArgs e)
    {
        if (_navigationDragging) { if (e.LeftButton != MouseButtonState.Pressed) FinishNavigationDrag(default, false); else UpdateNavigationDrag(e.GetPosition(this)); e.Handled = true; return; }
        if (_tileDragging)
        {
            if (e.LeftButton != MouseButtonState.Pressed) { FinishHomeTileDrag(default, false); return; }
            UpdateHomeTileDrag(e.GetPosition(this));
            e.Handled = true;
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed || _tileDragSource is not Button source ||
            _activeOperationCount != 0) return;
        Point p = e.GetPosition(this);
        if (Math.Abs(p.X - _tileDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _tileDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        if (IsNavigationModule(source)) { StartNavigationDrag(source, p); e.Handled = true; return; }
        bool fromTile = _homeTileButtons.ContainsValue(source);
        string? key = fromTile ? source.Tag as string : HomeNavigationButtons().GetValueOrDefault(source);
        if (key is null || !_homeTileButtons.TryGetValue(key, out Button? tile)) return;
        string[] original = CurrentHomeTileOrder();
        _tileDragFromTile = fromTile;
        if (_currentModule != "Home") ShowHome();
        _tileOriginalOrder = original;
        _draggedTileKey = key;
        _tileDragSource = null;
        Mouse.Capture(null);
        _tileDragging = true;
        if (!Mouse.Capture(this, CaptureMode.Element))
        {
            FinishHomeTileDrag(default, false);
            return;
        }
        var ghost = new Border
        {
            Width = 260, Height = 88, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            BorderBrush = DdvtPalette.Get("Accent"), Background = new VisualBrush(source) { Stretch = Stretch.Fill },
            Opacity = .94, IsHitTestVisible = false
        };
        _tileGhost = new Popup { PlacementTarget = this, Placement = PlacementMode.Relative,
            AllowsTransparency = true, IsHitTestVisible = false, StaysOpen = true, Child = ghost };
        if (fromTile) tile.Opacity = .28;
        UpdateHomeTileDrag(p);
        _tileGhost.IsOpen = true;
        e.Handled = true;
    }

    private void UpdateHomeTileDrag(Point p)
    {
        if (_tileGhost is not null)
        {
            _tileGhost.HorizontalOffset = p.X - 24;
            _tileGhost.VerticalOffset = p.Y - 22;
        }
        if (_draggedTileKey is null || _currentModule != "Home" || !HomePointInside(HomeTiles, p)) return;
        Button tile = _homeTileButtons[_draggedTileKey];
        if (!HomeTiles.Children.Contains(tile)) return;
        Point local = TranslatePoint(p, HomeTiles);
        Button? target = HomeTiles.Children.OfType<Button>().Where(b => b != tile)
            .FirstOrDefault(b => LayoutInformation.GetLayoutSlot(b).Contains(local));
        if (target is not null) SwapHomeTiles(tile, target);
    }

    private void SwapHomeTiles(Button tile, Button target)
    {
        int from = HomeTiles.Children.IndexOf(tile), to = HomeTiles.Children.IndexOf(target);
        if (from < 0 || to < 0 || from == to) return;
        var positions = new[] { tile, target }.ToDictionary(b => b, b => LayoutInformation.GetLayoutSlot(b).TopLeft);
        int low = Math.Min(from, to), high = Math.Max(from, to);
        UIElement lowTile = HomeTiles.Children[low], highTile = HomeTiles.Children[high];
        HomeTiles.Children.RemoveAt(high);
        HomeTiles.Children.RemoveAt(low);
        HomeTiles.Children.Insert(low, highTile);
        HomeTiles.Children.Insert(high, lowTile);
        HomeTiles.UpdateLayout();
        foreach (var (button, old) in positions)
        {
            Point now = LayoutInformation.GetLayoutSlot(button).TopLeft;
            var transform = new TranslateTransform();
            button.RenderTransform = transform;
            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
            transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(old.X - now.X, 0, TimeSpan.FromMilliseconds(190)) { EasingFunction = easing });
            transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(old.Y - now.Y, 0, TimeSpan.FromMilliseconds(190)) { EasingFunction = easing });
        }
    }

    private void FinishHomeTileDrag(Point p, bool commit)
    {
        if (!_tileDragging || _draggedTileKey is null) return;
        string key = _draggedTileKey;
        Button tile = _homeTileButtons[key];
        bool nav = commit && HomePointInside(Navigation, p);
        bool grid = commit && _currentModule == "Home" && HomePointInside(HomeTiles, p);
        _tileDragging = false;
        _draggedTileKey = null;
        if (_tileGhost is not null) { _tileGhost.IsOpen = false; _tileGhost = null; }
        if (Mouse.Captured == this) Mouse.Capture(null);
        tile.Opacity = 1;
        if (nav && _tileDragFromTile && _tileOriginalOrder.Contains(key))
            SetHomeTileOrder(_tileOriginalOrder.Where(k => k != key));
        else if (grid)
        {
            if (!HomeTiles.Children.Contains(tile))
            {
                Point local = TranslatePoint(p, HomeTiles);
                Button? target = HomeTiles.Children.OfType<Button>().FirstOrDefault(b => LayoutInformation.GetLayoutSlot(b).Contains(local));
                HomeTiles.Children.Add(tile);
                HomeTiles.UpdateLayout();
                if (target is not null) SwapHomeTiles(tile, target);
            }
        }
        else SetHomeTileOrder(_tileOriginalOrder);
        if (nav || grid)
        {
            string? error = AppSettings.SaveModuleValue("Options", "HomeTileOrder", string.Join("|", CurrentHomeTileOrder()));
            if (error is not null) OptionsError(error);
        }
    }
}
