using System.IO;
using System.Diagnostics;
using System.Collections.Concurrent;
using System.Text;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset.Core.Processes;

public enum ProcessOutputKind { Standard, Error }
public sealed record ProcessOutputEvent(ProcessOutputKind Kind, string Text, DateTime TimestampUtc, string ExecutablePath = "");
public sealed record ProcessResult(int ExitCode, TimeSpan Duration, string StandardOutput, string StandardError);

/// <summary>Tracks every child process so the application can terminate the full process trees on exit.</summary>
public static class ProcessLifetimeRegistry
{
    private static readonly ConcurrentDictionary<int, Process> Active = new();

    public static void Register(Process process)
    {
        try
        {
            int id = process.Id;
            Active[id] = process;
            process.Exited += (_, _) => { Active.TryRemove(id, out var removed); };
            if (process.HasExited) Active.TryRemove(id, out var removedNow);
        }
        catch (InvalidOperationException) { }
    }

    public static void Unregister(Process process)
    {
        try { Active.TryRemove(process.Id, out _); }
        catch (InvalidOperationException) { }
    }

    public static void TerminateAll()
    {
        foreach (var pair in Active.ToArray())
        {
            var process = pair.Value;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(3000);
                }
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            catch (NotSupportedException) { }
            finally { Active.TryRemove(pair.Key, out _); }
        }
    }
}

/// <summary>Runs external DDVT utilities and captures their output.</summary>
public sealed partial class ProcessRunner
{
    public AnalysisDebugLog? DebugLog { get; set; }
    public Action<string, string?>? Trace { get; set; }
    private readonly AsyncLocal<int> _logSuppression = new();
    private readonly AsyncLocal<int> _debugLogSuppression = new();
    private AnalysisDebugLog? EffectiveDebugLog => _debugLogSuppression.Value == 0 &&
        (_logSuppression.Value == 0 || DDVT.Toolset.Core.Settings.ProcessingSettings.DebugLogging) ? DebugLog : null;

    public IDisposable SuppressLogging(bool includeDebug = false)
    {
        _logSuppression.Value++;
        if (includeDebug) _debugLogSuppression.Value++;
        return new LoggingScope(this, includeDebug);
    }

    private sealed class LoggingScope : IDisposable
    {
        private ProcessRunner? _owner;
        private readonly bool _includeDebug;
        public LoggingScope(ProcessRunner owner, bool includeDebug) { _owner = owner; _includeDebug = includeDebug; }
        public void Dispose()
        {
            if (_owner is { } owner) { owner._logSuppression.Value--; if (_includeDebug) owner._debugLogSuppression.Value--; _owner = null; }
        }
    }
    internal bool RawOutput { get; set; }
    internal event Action? OutputSaving;
    internal void NotifyOutputSaving() => OutputSaving?.Invoke();
    public bool CaptureFileToolProgress { get; set; }
    public bool ReportFfmpegProgress { get; set; }
    public string[] FfmpegProgressArguments => ReportFfmpegProgress
        ? ["-nostats", "-stats_period", "0.2", "-progress", "pipe:2"] : [];
    internal event Action<string[]>? StepStarting;
    internal event Action<string, string[]>? CommandStarting;
    public event EventHandler<ProcessOutputEvent>? OutputReceived;
    internal event Action<string>? RecoverableWarning;
    internal void ReportRecoverableWarning(string detail) => RecoverableWarning?.Invoke(detail);

    private void ReportSuccessfulWarnings(string tool, ProcessResult result)
    {
        if (result.ExitCode != 0 || RecoverableWarning is null) return;
        var lines = result.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => System.Text.RegularExpressions.Regex.IsMatch(line,
                @"(?i)(\[(?:warning|warn|error)\]|\b(?:warning|warn|error)\s*:)"))
            .Distinct().Take(5).ToArray();
        if (lines.Length > 0) ReportRecoverableWarning(tool + ": " + string.Join(Environment.NewLine, lines));
    }

    public ProcessRunner(AnalysisDebugLog? debugLog = null) => DebugLog = debugLog;

    /// <summary>Runs a tool and maps a nonzero exit code to the caller's error type.</summary>
    public async Task<ProcessResult> RunRequiredAsync(string executable, IEnumerable<string> arguments,
        Func<ProcessResult, Exception> failure, string? workingDirectory = null, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(executable, arguments, workingDirectory, cancellationToken);
        if (result.ExitCode != 0) throw failure(result);
        return result;
    }
    public async Task<ProcessResult> RunAsync(string executable, IEnumerable<string> arguments,
        string? workingDirectory = null, CancellationToken cancellationToken = default, bool captureTerminal = false,
        Action<int>? processStarted = null)
    {
        var fullExecutable = Path.GetFullPath(executable);
        string[] argumentList = arguments.ToArray();
        string tool = Path.GetFileNameWithoutExtension(fullExecutable).ToLowerInvariant();
        if (tool == "ffmpeg") argumentList = AddFfmpegProgress(argumentList);
        if (tool == "mkvmerge" && (argumentList.Contains("-o") || argumentList.Contains("--output")) &&
            !argumentList.Contains("-J") && !argumentList.Contains("--identify"))
        {
            argumentList = argumentList.Where(arg => arg != "--stop-after-video-ends").ToArray();
            if (DDVT.Toolset.Core.Settings.ProcessingSettings.StopAfterVideoEnds)
                argumentList = ["--stop-after-video-ends", .. argumentList];
        }
        if (tool == "mkvmerge" && !argumentList.Contains("-J") && !argumentList.Contains("--identify") && !argumentList.Contains("--gui-mode") && !argumentList.Contains("--version"))
            argumentList = ["--gui-mode", .. argumentList];
        if (CaptureFileToolProgress && tool is ("dovi_tool" or "hdr10plus_tool") &&
            argumentList.FirstOrDefault() is ("inject" or "inject-rpu" or "editor" or "generate" or "mux"))
            captureTerminal = true;
        StepStarting?.Invoke(argumentList);
        CommandStarting?.Invoke(fullExecutable, argumentList);
        using var mountCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
            BluRayIsoMounts.TokenForArguments(argumentList));
        cancellationToken = mountCancellation.Token;
        cancellationToken.ThrowIfCancellationRequested();
        Trace?.Invoke("COMMAND", FormatCommand(fullExecutable, argumentList));
        ToolConsoleLog.Write(tool, "CMD", FormatCommand(fullExecutable, argumentList));
        EffectiveDebugLog?.WriteCommand(fullExecutable, argumentList, FormatCommand(fullExecutable, argumentList));
        if (!File.Exists(fullExecutable)) throw new FileNotFoundException(T("External tool not found."), fullExecutable);
        if (captureTerminal && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            var terminalResult = await Task.Run(() => TryRunTerminal(fullExecutable, argumentList,
                workingDirectory ?? Path.GetDirectoryName(fullExecutable)!, cancellationToken), cancellationToken);
            if (terminalResult != null) return terminalResult;
        }
        var startInfo = new ProcessStartInfo
        {
            FileName = fullExecutable,
            WorkingDirectory = workingDirectory is null
                ? Path.GetDirectoryName(fullExecutable)!
                : Path.GetFullPath(workingDirectory),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in argumentList) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        var stopwatch = Stopwatch.StartNew();
        if (!process.Start()) throw new InvalidOperationException(T("Could not start '{0}'.", fullExecutable));
        ProcessLifetimeRegistry.Register(process);
        processStarted?.Invoke(process.Id);

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var stdoutTask = PumpAsync(process.StandardOutput, ProcessOutputKind.Standard, stdout, fullExecutable);
        var stderrTask = PumpAsync(process.StandardError, ProcessOutputKind.Error, stderr, fullExecutable);
        using var registration = cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Ensure the process tree has terminated and both redirected pipes are drained.
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdoutTask, stderrTask);
            ProcessLifetimeRegistry.Unregister(process);
            EffectiveDebugLog?.Write("Process cancelled", $"Command: {FormatCommand(fullExecutable, argumentList)}");
            throw;
        }

        await Task.WhenAll(stdoutTask, stderrTask);
        ProcessLifetimeRegistry.Unregister(process);
        stopwatch.Stop();
        var result = new ProcessResult(process.ExitCode, stopwatch.Elapsed, stdout.ToString(), stderr.ToString());
        ToolConsoleLog.Write(tool, "EXIT", result.ExitCode.ToString());
        Trace?.Invoke("PROCESS RESULT", $"Exit: {result.ExitCode}\nElapsed: {result.Duration}\nSTDOUT:\n{result.StandardOutput}\nSTDERR:\n{result.StandardError}");
        EffectiveDebugLog?.Write("Process finished", $"Exit code: {result.ExitCode}\nElapsed: {result.Duration}" + (result.ExitCode != 0 ? $"\nError: {result.StandardError}" : ""));
        EffectiveDebugLog?.WriteDiagnostic(tool + " STDOUT", result.StandardOutput);
        EffectiveDebugLog?.WriteDiagnostic(tool + " STDERR", result.StandardError);
        ReportSuccessfulWarnings(Path.GetFileName(executable), result);
        return result;
    }

    /// <summary>Runs a producer and pipes its stdout directly into a consumer's stdin (no shell or cmd.exe).</summary>
    public async Task<(ProcessResult Producer, ProcessResult Consumer)> RunPipelineAsync(
        string producerExecutable, IEnumerable<string> producerArguments,
        string consumerExecutable, IEnumerable<string> consumerArguments,
        string? workingDirectory = null, CancellationToken cancellationToken = default)
    {
        string[] producerArgumentList = producerArguments.ToArray();
        string[] consumerArgumentList = consumerArguments.ToArray();
        if (Path.GetFileNameWithoutExtension(producerExecutable).Equals("ffmpeg", StringComparison.OrdinalIgnoreCase))
            producerArgumentList = AddFfmpegProgress(producerArgumentList);
        StepStarting?.Invoke(producerArgumentList);
        CommandStarting?.Invoke(consumerExecutable, consumerArgumentList);
        Trace?.Invoke("PIPELINE COMMAND", FormatCommand(Path.GetFullPath(producerExecutable), producerArgumentList) + " | " + FormatCommand(Path.GetFullPath(consumerExecutable), consumerArgumentList));
        ToolConsoleLog.Write("pipeline", "CMD", FormatCommand(Path.GetFullPath(producerExecutable), producerArgumentList) +
            " | " + FormatCommand(Path.GetFullPath(consumerExecutable), consumerArgumentList));
        EffectiveDebugLog?.WriteCommand(producerExecutable, producerArgumentList, FormatCommand(Path.GetFullPath(producerExecutable), producerArgumentList) + " | " + FormatCommand(Path.GetFullPath(consumerExecutable), consumerArgumentList));
        var producerInfo = CreateStartInfo(producerExecutable, producerArgumentList, workingDirectory);
        producerInfo.RedirectStandardOutput = true;
        producerInfo.RedirectStandardError = true;

        var consumerInfo = CreateStartInfo(consumerExecutable, consumerArgumentList, workingDirectory);
        consumerInfo.RedirectStandardInput = true;
        consumerInfo.RedirectStandardOutput = true;
        consumerInfo.RedirectStandardError = true;

        using var producer = new Process { StartInfo = producerInfo, EnableRaisingEvents = true };
        using var consumer = new Process { StartInfo = consumerInfo, EnableRaisingEvents = true };
        var producerWatch = Stopwatch.StartNew();
        var consumerWatch = Stopwatch.StartNew();

        if (!producer.Start()) throw new InvalidOperationException(T("Could not start '{0}'.", producerExecutable));
        ProcessLifetimeRegistry.Register(producer);
        try
        {
            if (!consumer.Start()) throw new InvalidOperationException(T("Could not start '{0}'.", consumerExecutable));
        }
        catch
        {
            try { producer.Kill(entireProcessTree: true); } catch { }
            ProcessLifetimeRegistry.Unregister(producer);
            throw;
        }
        ProcessLifetimeRegistry.Register(producer);
        ProcessLifetimeRegistry.Register(consumer);

        var producerErr = new StringBuilder();
        var consumerOut = new StringBuilder();
        var consumerErr = new StringBuilder();
        var drains = new[]
        {
            PumpAsync(producer.StandardError, ProcessOutputKind.Error, producerErr, producerInfo.FileName),
            PumpAsync(consumer.StandardOutput, ProcessOutputKind.Standard, consumerOut, consumerInfo.FileName),
            PumpAsync(consumer.StandardError, ProcessOutputKind.Error, consumerErr, consumerInfo.FileName)
        };

        using var registration = cancellationToken.Register(() =>
        {
            try { if (!producer.HasExited) producer.Kill(entireProcessTree: true); } catch { }
            try { if (!consumer.HasExited) consumer.Kill(entireProcessTree: true); } catch { }
        });

        Exception? pipeFailure = null;
        try
        {
            await producer.StandardOutput.BaseStream.CopyToAsync(consumer.StandardInput.BaseStream, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            if (ex is IOException)
            {
                pipeFailure = ex;
                try { if (!producer.HasExited) producer.Kill(entireProcessTree: true); } catch { }
            }
            if (ex is OperationCanceledException)
            {
                try { if (!producer.HasExited) producer.Kill(entireProcessTree: true); } catch { }
                try { if (!consumer.HasExited) consumer.Kill(entireProcessTree: true); } catch { }
                await Task.WhenAll(producer.WaitForExitAsync(CancellationToken.None), consumer.WaitForExitAsync(CancellationToken.None));
                await Task.WhenAll(drains);
                throw;
            }
        }
        finally
        {
            try { consumer.StandardInput.Close(); } catch { }
        }

        try
        {
            await Task.WhenAll(producer.WaitForExitAsync(cancellationToken), consumer.WaitForExitAsync(cancellationToken));
            await Task.WhenAll(drains);
        }
        catch (OperationCanceledException)
        {
            try { if (!producer.HasExited) producer.Kill(entireProcessTree: true); } catch { }
            try { if (!consumer.HasExited) consumer.Kill(entireProcessTree: true); } catch { }
            await Task.WhenAll(producer.WaitForExitAsync(CancellationToken.None), consumer.WaitForExitAsync(CancellationToken.None));
            await Task.WhenAll(drains);
            throw;
        }

        producerWatch.Stop();
        consumerWatch.Stop();
        if (pipeFailure is not null && consumer.ExitCode == 0)
            throw new IOException(T("The process pipeline ended unexpectedly while transferring standard output."), pipeFailure);

        ProcessLifetimeRegistry.Unregister(producer);
        ProcessLifetimeRegistry.Unregister(consumer);
        var result = (
            new ProcessResult(producer.ExitCode, producerWatch.Elapsed, string.Empty, producerErr.ToString()),
            new ProcessResult(consumer.ExitCode, consumerWatch.Elapsed, consumerOut.ToString(), consumerErr.ToString()));
        ToolConsoleLog.Write("pipeline", "EXIT", $"{producer.ExitCode} / {consumer.ExitCode}");
        Trace?.Invoke("PIPELINE RESULT", $"Producer exit: {result.Item1.ExitCode}\nElapsed: {result.Item1.Duration}\nSTDERR:\n{result.Item1.StandardError}\nConsumer exit: {result.Item2.ExitCode}\nElapsed: {result.Item2.Duration}\nSTDOUT:\n{result.Item2.StandardOutput}\nSTDERR:\n{result.Item2.StandardError}");
        EffectiveDebugLog?.Write("Process pipeline finished",
            $"Producer exit: {result.Item1.ExitCode} · {result.Item1.Duration}\nConsumer exit: {result.Item2.ExitCode} · {result.Item2.Duration}" + (result.Item1.ExitCode != 0 ? $"\nProducer error: {result.Item1.StandardError}" : "") + (result.Item2.ExitCode != 0 ? $"\nConsumer error: {result.Item2.StandardError}" : ""));
        EffectiveDebugLog?.WriteDiagnostic("Pipeline producer STDERR", result.Item1.StandardError);
        EffectiveDebugLog?.WriteDiagnostic("Pipeline consumer STDOUT", result.Item2.StandardOutput);
        EffectiveDebugLog?.WriteDiagnostic("Pipeline consumer STDERR", result.Item2.StandardError);
        if (result.Item1.ExitCode == 0 && result.Item2.ExitCode == 0)
        {
            ReportSuccessfulWarnings(Path.GetFileName(producerExecutable), result.Item1);
            ReportSuccessfulWarnings(Path.GetFileName(consumerExecutable), result.Item2);
        }
        return result;
    }

    private string[] AddFfmpegProgress(string[] args) =>
        ReportFfmpegProgress && args.Contains("-i") && !args.Contains("-progress")
            ? [.. FfmpegProgressArguments, .. args] : args;

    private static ProcessStartInfo CreateStartInfo(string executable, IEnumerable<string> arguments, string? workingDirectory)
    {
        var fullExecutable = Path.GetFullPath(executable);
        if (!File.Exists(fullExecutable)) throw new FileNotFoundException(T("External tool not found."), fullExecutable);
        var info = new ProcessStartInfo
        {
            FileName = fullExecutable,
            WorkingDirectory = workingDirectory is null ? Path.GetDirectoryName(fullExecutable)! : Path.GetFullPath(workingDirectory),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return info;
    }

    private static string FormatCommand(string executable, IEnumerable<string> arguments) =>
        "\"" + executable + "\" " + string.Join(" ", arguments.Select(argument =>
            "\"" + argument.Replace("\"", "\\\"", StringComparison.Ordinal) + "\""));

    // Split on CR as well as LF so tools such as FFmpeg can report progress in-place.
    private async Task PumpAsync(StreamReader reader, ProcessOutputKind kind, StringBuilder capture, string executablePath)
    {
        var pending = new StringBuilder();
        var buffer = new char[1024];
        void EmitPendingLine()
        {
            if (pending.Length == 0) return;
            string line = pending.ToString();
            pending.Clear();
            capture.AppendLine(line);
            ToolConsoleLog.Write(Path.GetFileNameWithoutExtension(executablePath),
                kind == ProcessOutputKind.Standard ? "OUT" : "ERR", line);
            var handlers = OutputReceived;
            if (handlers is null) return;
            var output = new ProcessOutputEvent(kind, line, DateTime.UtcNow, executablePath);
            foreach (EventHandler<ProcessOutputEvent> handler in handlers.GetInvocationList())
            {
                try { handler(this, output); }
                catch { /* A UI/log subscriber must not interrupt pipe draining. */ }
            }
        }

        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length))) > 0)
        {
            for (int i = 0; i < read; i++)
            {
                char ch = buffer[i];
                if (ch is '\r' or '\n') EmitPendingLine();
                else pending.Append(ch);
            }
        }
        EmitPendingLine();
    }


}
