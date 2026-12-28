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
    private bool _navigationDragging;
    private Button? _navigationDragSource;
    private Popup? _navigationGhost;
    private string[] _navigationOriginal = [];

    private StackPanel? _navigationDragPanel;
    private bool IsNavigationModule(Button button) => NavigationModules.Children.Contains(button) || NavigationUtilities.Children.Contains(button);

    private Dictionary<string, Button> NavigationModuleMap() =>
        HomeNavigationButtons().Where(pair => pair.Value != "About")
            .ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    private void InitializeNavigationOrder()
    {
        var modules = NavigationModuleMap();
        string[] initial = ["Hybrid", "Demuxer", "Injector", "Remover", "Generator", "MKVtoMP4", "MediaInfo", "Options", "Logs"];
        string? saved = AppSettings.LoadModule("Options")["NavigationModuleOrder"]?.ToString();
        SetNavigationOrder((saved ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Concat(initial).Where(modules.ContainsKey).Distinct(StringComparer.Ordinal));
    }

    private string[] CurrentNavigationOrder()
    {
        var keys = NavigationModuleMap();
        return NavigationModules.Children.OfType<Button>().Concat(NavigationUtilities.Children.OfType<Button>())
            .Select(button => keys.First(pair => pair.Value == button).Key).ToArray();
    }

    private void SetNavigationOrder(IEnumerable<string> order)
    {
        var modules = NavigationModuleMap();
        string[] keys = order.ToArray();
        NavigationModules.Children.Clear();
        NavigationUtilities.Children.Clear();
        foreach (string key in keys)
            if (modules.TryGetValue(key, out var button))
                (key is "Options" or "Logs" ? NavigationUtilities : NavigationModules).Children.Add(button);
    }

    private void StartNavigationDrag(Button source, Point point)
    {
        _navigationOriginal = CurrentNavigationOrder();
        _navigationDragPanel = NavigationUtilities.Children.Contains(source) ? NavigationUtilities : NavigationModules;
        _navigationDragSource = source;
        _tileDragSource = null;
        Mouse.Capture(null);
        _navigationDragging = true;
        if (!Mouse.Capture(this, CaptureMode.Element)) { FinishNavigationDrag(default, false); return; }
        _navigationGhost = new Popup
        {
            PlacementTarget = this, Placement = PlacementMode.Relative, AllowsTransparency = true,
            IsHitTestVisible = false, StaysOpen = true,
            Child = new System.Windows.Controls.Image
            {
                Width = Math.Max(1, source.ActualWidth), Height = Math.Max(1, source.ActualHeight),
                Source = CaptureNavigationButton(source), Stretch = Stretch.None,
                Opacity = .94, IsHitTestVisible = false
            }
        };
        UpdateNavigationDrag(point);
        _navigationGhost.IsOpen = true;
        source.Opacity = .28;
    }

    private static System.Windows.Media.Imaging.BitmapSource CaptureNavigationButton(Button source)
    {
        var dpi = VisualTreeHelper.GetDpi(source);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(source.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(source.ActualHeight * dpi.DpiScaleY)),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(source);
        bitmap.Freeze();
        return bitmap;
    }

    private void UpdateNavigationDrag(Point point)
    {
        if (_navigationGhost is not null)
        {
            _navigationGhost.HorizontalOffset = point.X - 20;
            _navigationGhost.VerticalOffset = point.Y - 18;
        }
        if (_navigationDragSource is not Button source || _navigationDragPanel is not StackPanel panel || !HomePointInside(panel, point)) return;
        Point local = TranslatePoint(point, panel);
        Button? target = panel.Children.OfType<Button>().FirstOrDefault(button =>
            button != source && LayoutInformation.GetLayoutSlot(button).Contains(local));
        if (target is null) return;
        int from = panel.Children.IndexOf(source), to = panel.Children.IndexOf(target);
        if (from < 0 || to < 0) return;
        var positions = new[] { source, target }.ToDictionary(button => button, button => LayoutInformation.GetLayoutSlot(button).TopLeft);
        int low = Math.Min(from, to), high = Math.Max(from, to);
        UIElement first = panel.Children[low], last = panel.Children[high];
        panel.Children.RemoveAt(high);
        panel.Children.RemoveAt(low);
        panel.Children.Insert(low, last);
        panel.Children.Insert(high, first);
        panel.UpdateLayout();
        foreach (var (button, old) in positions)
        {
            Point now = LayoutInformation.GetLayoutSlot(button).TopLeft;
            var transform = new TranslateTransform();
            button.RenderTransform = transform;
            transform.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(old.Y - now.Y, 0, TimeSpan.FromMilliseconds(190))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    private void FinishNavigationDrag(Point point, bool commit)
    {
        if (!_navigationDragging) return;
        Button? source = _navigationDragSource;
        StackPanel? panel = _navigationDragPanel;
        _navigationDragPanel = null;
        bool inNavigation = commit && panel is not null && HomePointInside(panel, point);
        bool inTiles = commit && _currentModule == "Home" && HomePointInside(HomeTiles, point);
        _navigationDragging = false;
        _navigationDragSource = null;
        if (_navigationGhost is not null) { _navigationGhost.IsOpen = false; _navigationGhost = null; }
        if (Mouse.Captured == this) Mouse.Capture(null);
        if (source is not null) source.Opacity = 1;
        if (!inNavigation && !inTiles) { SetNavigationOrder(_navigationOriginal); return; }
        if (inTiles)
        {
            SetNavigationOrder(_navigationOriginal);
            if (source is not null && HomeNavigationButtons().TryGetValue(source, out string? key) &&
                _homeTileButtons.TryGetValue(key, out var tile))
            {
                Point local = TranslatePoint(point, HomeTiles);
                Button? target = HomeTiles.Children.OfType<Button>().FirstOrDefault(b => b != tile && LayoutInformation.GetLayoutSlot(b).Contains(local));
                if (!HomeTiles.Children.Contains(tile)) HomeTiles.Children.Add(tile);
                HomeTiles.UpdateLayout();
                if (target is not null) SwapHomeTiles(tile, target);
                string? tileError = AppSettings.SaveModuleValue("Options", "HomeTileOrder", string.Join("|", CurrentHomeTileOrder()));
                if (tileError is not null) OptionsError(tileError);
            }
            return;
        }
        string? error = AppSettings.SaveModuleValue("Options", "NavigationModuleOrder", string.Join("|", CurrentNavigationOrder()));
        if (error is not null) OptionsError(error);
    }
}
