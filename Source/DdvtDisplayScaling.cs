using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DDVT.Toolset;

/// <summary>Scales DDVT window content relative to the 2560×1440 design surface.</summary>
internal static class DdvtDisplayScaling
{
    private static readonly ConditionalWeakTable<Window, WindowScale> Windows = new();

    internal static void Initialize() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window window)
                    Windows.GetValue(window, w => new WindowScale(w));
            }));

    internal static double Factor(Window window) =>
        Windows.TryGetValue(window, out var state) ? state.Factor : 1;

    private sealed class WindowScale
    {
        private readonly Window _window;
        private readonly ScaleTransform _transform = new();
        private readonly DispatcherTimer _timer;
        private HwndSource? _source;
        internal double Factor { get; private set; } = 1;

        internal WindowScale(Window window)
        {
            _window = window;
            _timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
                { Interval = TimeSpan.FromMilliseconds(180) };
            _timer.Tick += (_, _) => { _timer.Stop(); Update(); };
            if (window.Content is not FrameworkElement content) return;
            // Preserve the visual tree, namescopes and existing layout transforms.
            var transforms = new TransformGroup();
            if (content.LayoutTransform is { } original && original != Transform.Identity)
                transforms.Children.Add(original);
            transforms.Children.Add(_transform);
            content.LayoutTransform = transforms;
            _source = PresentationSource.FromVisual(window) as HwndSource;
            _source?.AddHook(MessageHook);
            window.Closed += (_, _) =>
            {
                _timer.Stop();
                _source?.RemoveHook(MessageHook);
            };
            Update();
        }

        private IntPtr MessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Re-evaluate after a move or a per-monitor DPI change has settled.
            if (message is 0x0232 or 0x02E0 or 0x007E)
            {
                _timer.Stop();
                _timer.Start();
            }
            return IntPtr.Zero;
        }

        private void Update()
        {
            var handle = new WindowInteropHelper(_window).Handle;
            if (handle == IntPtr.Zero) return;
            var monitor = MonitorFromWindow(handle, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return;
            uint dpi = GetDpiForWindow(handle);
            double dpiScale = dpi > 0 ? dpi / 96.0 : 1;
            double resolutionScale = Math.Min((info.Monitor.Right - info.Monitor.Left) / 2560.0,
                (info.Monitor.Bottom - info.Monitor.Top) / 1440.0);
            if (resolutionScale <= 0) return;
            double next = resolutionScale / dpiScale;
            if (Math.Abs(next - Factor) < 0.001) return;
            double ratio = next / Factor;
            Factor = next;
            _transform.ScaleX = _transform.ScaleY = next;

            double workWidth = (info.Work.Right - info.Work.Left) / dpiScale;
            double workHeight = (info.Work.Bottom - info.Work.Top) / dpiScale;
            double width = double.IsFinite(_window.Width) ? _window.Width : _window.ActualWidth;
            double height = double.IsFinite(_window.Height) ? _window.Height : _window.ActualHeight;
            double minWidth = Math.Min(_window.MinWidth * ratio, workWidth);
            double minHeight = Math.Min(_window.MinHeight * ratio, workHeight);
            _window.MinWidth = 0;
            _window.MinHeight = 0;
            _window.MaxWidth = workWidth;
            _window.MaxHeight = workHeight;
            _window.MinWidth = minWidth;
            _window.MinHeight = minHeight;
            if (_window.WindowState == WindowState.Normal)
            {
                if (_window.SizeToContent is SizeToContent.Manual or SizeToContent.Height)
                    _window.Width = Math.Clamp(width * ratio, minWidth, workWidth);
                if (_window.SizeToContent is SizeToContent.Manual or SizeToContent.Width)
                    _window.Height = Math.Clamp(height * ratio, minHeight, workHeight);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
}
