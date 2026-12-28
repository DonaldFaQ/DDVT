using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DDVT.Toolset;

internal static class InfoBadgeHover
{
    private static readonly ConditionalWeakTable<Window, WindowHover> Windows = new();
    private static readonly ConditionalWeakTable<Border, object> Registered = new();

    internal static void Register(Border badge)
    {
        if (Registered.TryGetValue(badge, out _)) return;
        Registered.Add(badge, new object());
        ToolTipService.SetIsEnabled(badge, false);
        badge.Loaded += (_, _) =>
        {
            DisableNativeToolTips(badge);
            if (Window.GetWindow(badge) is { } window)
                Windows.GetValue(window, w => new WindowHover(w)).Add(badge);
        };
        badge.Unloaded += (_, _) =>
        {
            if (Window.GetWindow(badge) is { } window && Windows.TryGetValue(window, out var hover))
                hover.Remove(badge);
        };
    }

    private static void DisableNativeToolTips(DependencyObject node)
    {
        if (node is FrameworkElement element)
            ToolTipService.SetIsEnabled(element, false);
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
            DisableNativeToolTips(VisualTreeHelper.GetChild(node, i));
    }
    private static string GetLabel(DependencyObject node)
    {
        if (node is FrameworkElement element && element.ToolTip is string tip && !string.IsNullOrWhiteSpace(tip))
            return tip;
        if (node is TextBlock text) return text.Text;
        if (node is Panel panel)
            return string.Join(" ", panel.Children.Cast<UIElement>().Select(GetLabel).Where(s => !string.IsNullOrWhiteSpace(s)));
        if (node is Border border && border.Child is { } child) return GetLabel(child);
        return "";
    }

    private sealed class WindowHover
    {
        private const double HitPadding = 10;
        private readonly Window window;
        private readonly HashSet<Border> badges = [];
        private readonly DispatcherTimer timer;
        private Border? current;
        private ToolTip? popup;
        private Cursor? previousCursor;
        private bool previousForce;
        private bool cursorSet;

        internal WindowHover(Window window)
        {
            this.window = window;
            timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(350) };
            timer.Tick += (_, _) => { timer.Stop(); ShowTip(); };
            window.PreviewMouseMove += OnMove;
            window.PreviewMouseLeftButtonDown += OnClick;
            window.MouseLeave += (_, _) => Change(null);
            window.Deactivated += (_, _) => Change(null);
            window.Closed += (_, _) => { Change(null); timer.Stop(); badges.Clear(); };
        }

        internal void Add(Border badge) => badges.Add(badge);
        internal void Remove(Border badge)
        {
            badges.Remove(badge);
            if (current == badge) Change(null);
        }

        private void OnClick(object sender, MouseButtonEventArgs e)
        {
            if (current?.Child is not { } child || GlossaryHelp.Resolve(GetLabel(child)) is not { } term) return;
            Point point = e.GetPosition(current);
            if (!new Rect(current.RenderSize).Contains(point)) return;
            e.Handled = true;
            Change(null);
            DdvtHelpWindow.ShowGlossary(window, term.Key);
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            Point point = e.GetPosition(window);
            Border? best = null;
            double distance = double.MaxValue;
            foreach (var badge in badges)
            {
                if (!badge.IsVisible || !badge.IsEnabled || badge.ActualWidth <= 0 || badge.ActualHeight <= 0) continue;
                try
                {
                    Rect bounds = badge.TransformToAncestor(window).TransformBounds(new Rect(badge.RenderSize));
                    double dx = Math.Max(0, Math.Max(bounds.Left - point.X, point.X - bounds.Right));
                    double dy = Math.Max(0, Math.Max(bounds.Top - point.Y, point.Y - bounds.Bottom));
                    if (dx > HitPadding || dy > HitPadding) continue;
                    double d = dx * dx + dy * dy;
                    if (d < distance) { distance = d; best = badge; }
                }
                catch (InvalidOperationException) { }
            }
            Change(best);
        }

        private void Change(Border? next)
        {
            if (current == next) return;
            timer.Stop();
            if (popup is not null) { popup.IsOpen = false; popup = null; }
            if (cursorSet)
            {
                window.Cursor = previousCursor;
                window.ForceCursor = previousForce;
                cursorSet = false;
            }
            current = next;
            if (next is null) return;
            previousCursor = window.Cursor;
            previousForce = window.ForceCursor;
            if (next.Child is not { } child || GlossaryHelp.Resolve(GetLabel(child)) is null) { timer.Start(); return; }
            window.Cursor = Cursors.Help;
            window.ForceCursor = true;
            cursorSet = true;
            timer.Start();
        }

        private void ShowTip()
        {
            if (current?.Child is not { } child || !current.IsVisible) return;
            string label = GetLabel(child);
            if (string.IsNullOrWhiteSpace(label)) return;
            popup = new ToolTip
            {
                PlacementTarget = current,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                StaysOpen = true,
                IsHitTestVisible = false,
                Content = new TextBlock { Text = GlossaryHelp.Resolve(label) is null ? label : label + Environment.NewLine + DDVT.Toolset.Core.Settings.LanguageCatalog.T("Click to open glossary"), FontSize = 14, FontWeight = FontWeights.Bold }
            };
            popup.IsOpen = true;
        }
    }
}
