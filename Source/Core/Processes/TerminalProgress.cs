using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace DDVT.Toolset.Core.Processes;

public sealed partial class ProcessRunner
{
    // Windows ConPTY gives file-based tools a private terminal without a visible console.
    // Only fall back to ordinary redirection BEFORE launch. Never repeat an export.
    private ProcessResult? TryRunTerminal(string exe, string[] args, string directory, CancellationToken token)
    {
        if (args.Any(a => a.Contains('"') || a.EndsWith('\\'))) return null;
        bool started = false;
        try
        {
            token.ThrowIfCancellationRequested();
            using var input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.None);
            using var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None);
            int hr = Native.CreatePseudoConsole(100 | (24 << 16), input.ClientSafePipeHandle,
                output.ClientSafePipeHandle, 0, out var console);
            if (hr < 0)
            {
                DebugLog?.Write("ConPTY", $"Unavailable (0x{hr:X8})");
                Trace?.Invoke("ConPTY", $"Unavailable (0x{hr:X8})");
                return null;
            }
            // Drain on a separate thread even during ClosePseudoConsole, which can flush a last frame.
            var drain = Task.Factory.StartNew(() => ReadTerminal(output, exe), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            var timer = Stopwatch.StartNew();
            int exit;
            try
            {
                input.DisposeLocalCopyOfClientHandle();
                output.DisposeLocalCopyOfClientHandle();
                token.ThrowIfCancellationRequested();
                var child = Native.Launch(console, exe, args, directory);
                started = true;
                using var processHandle = new SafeProcessHandle(child.Process, ownsHandle: true);
                Native.CloseHandle(child.Thread);
                Process? process = null;
                try
                {
                    try
                    {
                        process = Process.GetProcessById(child.ProcessId);
                        ProcessLifetimeRegistry.Register(process);
                    }
                    catch (ArgumentException) { } // A very short task may already have exited.
                    using var cancel = token.Register(() => Native.TerminateProcess(processHandle, 1));
                    if (Native.WaitForSingleObject(processHandle, uint.MaxValue) != 0 ||
                        !Native.GetExitCodeProcess(processHandle, out exit))
                        throw new Win32Exception();
                }
                finally
                {
                    if (process != null)
                    {
                        ProcessLifetimeRegistry.Unregister(process);
                        process.Dispose();
                    }
                }
            }
            finally
            {
                Native.ClosePseudoConsole(console);
                drain.GetAwaiter().GetResult();
            }
            string text = drain.Result;
            ToolConsoleLog.Write(Path.GetFileNameWithoutExtension(exe), "EXIT", exit.ToString());
            DebugLog?.Write("ConPTY", $"Exit: {exit}\nElapsed: {timer.Elapsed}\n{text}");
            token.ThrowIfCancellationRequested();
            return new ProcessResult(exit, timer.Elapsed, text, "");
        }
        catch (Exception ex) when (!started && ex is Win32Exception or EntryPointNotFoundException or IOException)
        {
            DebugLog?.Write("ConPTY", ex.Message);
            Trace?.Invoke("ConPTY", ex.ToString());
            return null;
        }
    }

    private string ReadTerminal(Stream stream, string exe)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        var text = new StringBuilder();
        var pending = new StringBuilder();
        var buffer = new char[2048];
        int read;
        int previous = -1;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < read; i++)
            {
                char c = buffer[i];
                pending.Append(c);
                // VT cursor updates need not contain CR or LF. Keep partial numbers across reads.
                if (c is '%' or '\r' or '\n' || pending.Length >= 8192)
                {
                    string line = Regex.Replace(pending.ToString(), @"\x1B\[[0-?]*[ -/]*[@-~]", "").Trim();
                    pending.Clear();
                    ToolConsoleLog.Write(Path.GetFileNameWithoutExtension(exe), "TTY", line);
                    var match = Regex.Match(line, @"(?<!\d)(\d{1,3})\s*%$");
                    if (match.Success && int.TryParse(match.Groups[1].Value, out var pct) && pct <= 100)
                    {
                        if (pct == previous) continue;
                        previous = pct;
                        var update = new ProcessOutputEvent(ProcessOutputKind.Standard, $"{pct}%", DateTime.UtcNow, exe);
                        try { OutputReceived?.Invoke(this, update); } catch { /* Keep draining the console. */ }
                        text.Append($"{pct}% ");
                    }
                    else if (line.Length > 0) text.AppendLine(line);
                }
            }
        }
        // Drop terminal title and cursor sequences from the diagnostic log.
        return Regex.Replace(text.Append(pending).ToString(), @"\x1B\]0;[^\x07]*\x07|\x1B\[[0-?]*[ -/]*[@-~]", "");
    }

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct ProcessInfo
        {
            internal IntPtr Process, Thread;
            internal int ProcessId, ThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct StartupInfoEx
        {
            public int Size;
            public IntPtr Reserved, Desktop, Title;
            public int X, Y, Width, Height, Columns, Rows, Attributes, Flags;
            public short ShowWindow, ReservedSize;
            public IntPtr ReservedData, StdIn, StdOut, StdErr, AttributeList;
        }

        internal static ProcessInfo Launch(IntPtr console, string exe, string[] args, string directory)
        {
            nuint size = 0;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            if (size == 0) throw new Win32Exception();
            var list = Marshal.AllocHGlobal((nint)size);
            bool initialized = false;
            try
            {
                initialized = InitializeProcThreadAttributeList(list, 1, 0, ref size);
                const int pseudoConsoleAttribute = 0x00020016;
                if (!initialized || !UpdateProcThreadAttribute(list, 0, pseudoConsoleAttribute, console,
                    (nuint)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception();
                // Prevent redirected parent standard handles from being duplicated into the PTY client.
                var startup = new StartupInfoEx { Size = Marshal.SizeOf<StartupInfoEx>(), AttributeList = list, Flags = 0x100 };
                // Only change the private terminal's environment. TERM=dumb and NO_COLOR
                // independently disable dovi_tool's percentage display.
                var environment = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                    .Where(e => !string.Equals((string)e.Key, "NO_COLOR", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals((string)e.Key, "TERM", StringComparison.OrdinalIgnoreCase))
                    .Select(e => $"{e.Key}={e.Value}")
                    .Append("TERM=xterm-256color")
                    .OrderBy(e => e, StringComparer.OrdinalIgnoreCase);
                string block = string.Join('\0', environment) + "\0\0";
                const int extendedStartupInfo = 0x80000, unicodeEnvironment = 0x400;
                var command = new StringBuilder(FormatCommand(exe, args));
                if (!CreateProcessW(exe, command, IntPtr.Zero, IntPtr.Zero, false,
                    extendedStartupInfo | unicodeEnvironment, block, directory, ref startup, out var child))
                    throw new Win32Exception();
                return child;
            }
            finally
            {
                if (initialized) DeleteProcThreadAttributeList(list);
                Marshal.FreeHGlobal(list);
            }
        }

        [DllImport("kernel32.dll")] internal static extern int CreatePseudoConsole(int size, SafePipeHandle input, SafePipeHandle output, int flags, out IntPtr console);
        [DllImport("kernel32.dll")] internal static extern void ClosePseudoConsole(IntPtr console);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref nuint size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(IntPtr list, int flags, nint key, IntPtr value, nuint length, IntPtr previous, IntPtr returned);
        [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool CreateProcessW(string exe, StringBuilder cmd, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, int flags, string environment, string directory, ref StartupInfoEx startup, out ProcessInfo child);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern uint WaitForSingleObject(SafeProcessHandle handle, uint timeout);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool GetExitCodeProcess(SafeProcessHandle handle, out int exit);
        [DllImport("kernel32.dll")] internal static extern bool TerminateProcess(SafeProcessHandle handle, uint code);
        [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);
    }
}
