using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace DDVT.Toolset;

internal static class SingleInstance
{
    private static Mutex? mutex;
    private static CancellationTokenSource? cancellation;
    private const string Name = "Local\\DDVT-Toolset-Desktop";
    private const string PipeName = "DDVT-Toolset-Launch-v1";

    internal static bool TryStart(string[] arguments, Action<string[]> receive)
    {
        mutex = new Mutex(true, Name, out bool owner);
        if (!owner)
        {
            mutex.Dispose();
            mutex = null;
            AllowSetForegroundWindow(-1);
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.None);
            client.Connect(5000);
            using var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine(JsonSerializer.Serialize(arguments));
            return false;
        }
        cancellation = new CancellationTokenSource();
        _ = ListenAsync(receive, cancellation.Token);
        return true;
    }

    private static async Task ListenAsync(Action<string[]> receive, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(token);
                using var reader = new StreamReader(server, Encoding.UTF8);
                string? message = await reader.ReadLineAsync(token);
                if (message is null) continue;
                string[]? arguments = JsonSerializer.Deserialize<string[]>(message);
                if (arguments is not null)
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() => receive(arguments)));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                if (!token.IsCancellationRequested)
                    await Task.Delay(100, token).ConfigureAwait(false);
            }
        }
    }

    internal static void Activate(Window? window)
    {
        if (window is null) return;
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero) SetForegroundWindow(handle);
    }

    internal static void Dispose()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation = null;
        if (mutex is not null)
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
            mutex = null;
        }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
}
