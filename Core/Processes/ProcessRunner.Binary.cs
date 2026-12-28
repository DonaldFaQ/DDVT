using System.Diagnostics;
using System.Text;

namespace DDVT.Toolset.Core.Processes;

public sealed partial class ProcessRunner
{
    internal async Task<TResult> ReadBinaryAsync<TResult>(string executable, string[] arguments,
        Func<Stream, CancellationToken, Task<TResult>> read, CancellationToken token)
    {
        string full = Path.GetFullPath(executable);
        ToolConsoleLog.Write(Path.GetFileNameWithoutExtension(full), "CMD", FormatCommand(full, arguments));
        Trace?.Invoke("COMMAND", FormatCommand(full, arguments));
        EffectiveDebugLog?.WriteCommand(full, arguments, FormatCommand(full, arguments));
        var info = CreateStartInfo(full, arguments, null);
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        if (!process.Start()) throw new IOException(T("Could not start '{0}'.", full));
        ProcessLifetimeRegistry.Register(process);
        var errors = new StringBuilder();
        var drain = PumpAsync(process.StandardError, ProcessOutputKind.Error, errors, full);
        using var registration = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        try
        {
            TResult result = await read(process.StandardOutput.BaseStream, token).ConfigureAwait(false);
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            await drain.ConfigureAwait(false);
            if (process.ExitCode != 0) throw new IOException(errors.ToString());
            return result;
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await drain.ConfigureAwait(false);
            ProcessLifetimeRegistry.Unregister(process);
        }
    }
}
