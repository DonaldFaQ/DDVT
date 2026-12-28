using System.Diagnostics;
using System.IO;
using DDVT.Toolset.Core.Processes;
using System.Net.Http;
using System.Text;

namespace DDVT.Toolset.Core.Tools;

internal sealed class Mp4BoxBuildToolsMissingException : IOException { }

internal static class Mp4BoxBuilder
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    internal static async Task BuildAsync(string source, string output, string work, CancellationToken token,
        IProgress<UpdateProgress>? progress = null)
    {
        string script = Path.Combine(work, "BuildMp4Box.ps1");
        using (var input = typeof(Mp4BoxBuilder).Assembly.GetManifestResourceStream("DDVT.BuildMp4Box.ps1")
            ?? throw new IOException("MP4Box build routine missing."))
        using (var file = File.Create(script)) await input.CopyToAsync(file, token);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-SourceRoot", source, "-OutputFile", output })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("MP4Box build could not start.");
        async Task<string> ReadBuildOutput()
        {
            var log = new StringBuilder();
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
            {
                const string prefix = "DDVT_BUILD_PROGRESS ";
                if (line.StartsWith(prefix, StringComparison.Ordinal) &&
                    int.TryParse(line.AsSpan(prefix.Length), out int percent))
                    progress?.Report(new(true, Math.Clamp(percent, 0, 100), 100, Building: true));
                else
                {
                    log.AppendLine(line);
                    if (log.Length > 12000) log.Remove(0, log.Length - 8000);
                }
            }
            return log.ToString();
        }
        Task<string> stdout = ReadBuildOutput();
        Task<string> stderr = process.StandardError.ReadToEndAsync(token);
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(true); throw; }
        string outputText = await stdout, errorText = await stderr;
        if (process.ExitCode == 20) throw new Mp4BoxBuildToolsMissingException();
        if (process.ExitCode != 0 || !File.Exists(output))
        {
            string details = string.IsNullOrWhiteSpace(errorText) ? outputText : errorText;
            throw new IOException(details.Length > 2500 ? details[^2500..] : details);
        }
    }

    internal static async Task<bool> InstallBuildToolsAsync(CancellationToken token)
    {
        using var temp = TempArtifactRegistry.BeginOperation();
        string installer = Path.Combine(temp.DirectoryPath, "vs_buildtools.exe");
        await UpdateTransfer.DownloadAsync(Http, new Uri("https://aka.ms/vs/17/release/vs_buildtools.exe"), installer, null, token);
        var start = new ProcessStartInfo(installer) { UseShellExecute = true, Verb = "runas" };
        foreach (string arg in new[] { "--passive", "--wait", "--norestart", "--add", "Microsoft.VisualStudio.Workload.VCTools", "--includeRecommended" })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Visual Studio installer could not start.");
        await process.WaitForExitAsync(token);
        return process.ExitCode is 0 or 3010;
    }
}
