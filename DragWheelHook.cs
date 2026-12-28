using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

/// <summary>Forwards wheel input to the pairing viewport while OLE owns the drag loop.</summary>
internal sealed class DragWheelHook : IDisposable
{
    private const int MouseLowLevel = 14, MouseWheel = 0x020A;
    private readonly ScrollViewer viewport;
    private readonly HookProc callback;
    private IntPtr hook;

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        public int X, Y;
        public uint MouseDataValue, Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr handle, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    public DragWheelHook(ScrollViewer viewport)
    {
        this.viewport = viewport;
        callback = OnMouse;
        hook = SetWindowsHookEx(MouseLowLevel, callback, GetModuleHandle(null), 0);
    }

    private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && message.ToInt32() == MouseWheel && viewport.IsVisible && PresentationSource.FromVisual(viewport) is not null)
        {
            var mouse = Marshal.PtrToStructure<MouseData>(data);
            var point = viewport.PointFromScreen(new Point(mouse.X, mouse.Y));
            if (point.X >= 0 && point.Y >= 0 && point.X < viewport.ActualWidth && point.Y < viewport.ActualHeight)
            {
                int delta = unchecked((short)(mouse.MouseDataValue >> 16));
                viewport.Dispatcher.BeginInvoke(new Action(() => viewport.ScrollToVerticalOffset(viewport.VerticalOffset - delta)));
                return new IntPtr(1);
            }
        }
        return CallNextHookEx(hook, code, message, data);
    }

    public void Dispose()
    {
        if (hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
        GC.KeepAlive(callback);
    }
}