using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DDVT.Toolset.Core.Processes;

public sealed class MadVrBugReportException(string message) : Exception(message) { }

internal static class MadVrBugReportMonitor
{
    public static async Task<ProcessResult> MeasureAsync(ProcessRunner runner, string executable,
        string input, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
        var started = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> monitor = WatchAsync(started.Task, linked);
        ProcessResult? result = null;
        bool reportOpened;
        try
        {
            result = await runner.RunAsync(executable, [input], Path.GetDirectoryName(input),
                linked.Token, processStarted: id => started.TrySetResult(id));
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested && !token.IsCancellationRequested)
        {
            // The monitor cancelled this measurement after detecting the report.
        }
        finally
        {
            linked.Cancel();
            reportOpened = await monitor;
        }

        token.ThrowIfCancellationRequested();
        if (reportOpened)
            throw new MadVrBugReportException(T("An error occurred in madVR."));
        return result ?? throw new OperationCanceledException(token);
    }

    private static async Task<bool> WatchAsync(Task<int> started, CancellationTokenSource cancellation)
    {
        try
        {
            int root = await started.WaitAsync(cancellation.Token);
            while (!cancellation.IsCancellationRequested)
            {
                int? reportProcess = FindReportProcess(root);
                if (reportProcess is int id)
                {
                    cancellation.Cancel();
                    if (id != root)
                    {
                        try
                        {
                            using var process = Process.GetProcessById(id);
                            if (!process.HasExited) process.Kill(entireProcessTree: true);
                        }
                        catch (ArgumentException) { }
                        catch (InvalidOperationException) { }
                        catch (System.ComponentModel.Win32Exception) { }
                    }
                    return true;
                }
                await Task.Delay(250, cancellation.Token);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        return false;
    }

    private static int? FindReportProcess(int root)
    {
        var candidates = new List<int>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window)) return true;
            int length = GetWindowTextLength(window);
            if (length <= 0 || length > 1024) return true;
            var title = new StringBuilder(length + 1);
            if (GetWindowText(window, title, title.Capacity) == 0) return true;
            string caption = title.ToString().Trim();
            bool report = Regex.IsMatch(caption, @"madVR.*bug\s*report|bug\s*report.*madVR",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            // madMeasureHDR actually displays a dialog titled only "madVR".
            // Confirm its error text so the normal measurement window is left alone.
            if (!report && caption.Equals("madVR", StringComparison.OrdinalIgnoreCase))
                report = HasErrorControl(window);
            if (!report) return true;
            if (GetWindowThreadProcessId(window, out uint id) == 0) return true;
            if (id != 0) candidates.Add((int)id);
            return true;
        }, IntPtr.Zero);
        if (candidates.Count == 0) return null;

        var parents = ReadParents();
        foreach (int candidate in candidates)
        {
            int current = candidate;
            var visited = new HashSet<int>();
            while (visited.Add(current))
            {
                if (current == root) return candidate;
                if (!parents.TryGetValue(current, out current) || current <= 0) break;
            }
        }
        return null;
    }

    private static bool HasErrorControl(IntPtr window)
    {
        bool found = false;
        EnumChildWindows(window, (child, _) =>
        {
            var text = new StringBuilder(512);
            // WM_GETTEXT is marshalled by Windows across processes. Limit the wait
            // so an unresponsive renderer cannot block the monitor.
            SendMessageTimeout(child, 0x000D, (UIntPtr)text.Capacity, text, 0x0002, 100, out var ignored);
            string caption = text.ToString();
            found = caption.Contains("An error occurred in madVR", StringComparison.OrdinalIgnoreCase) ||
                    caption.Contains("close application", StringComparison.OrdinalIgnoreCase);
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    private static Dictionary<int, int> ReadParents()
    {
        var result = new Dictionary<int, int>();
        IntPtr snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == new IntPtr(-1)) return result;
        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            if (Process32First(snapshot, ref entry))
                do { result[(int)entry.ProcessId] = (int)entry.ParentProcessId; }
                while (Process32Next(snapshot, ref entry));
        }
        finally { CloseHandle(snapshot); }
        return result;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, ProcessId;
        public UIntPtr DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    private delegate bool WindowCallback(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, WindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr wParam,
        StringBuilder text, uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
