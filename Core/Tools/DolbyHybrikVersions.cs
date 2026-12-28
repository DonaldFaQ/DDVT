using System.Diagnostics;
using System.Text.RegularExpressions;
using DDVT.Toolset.Core.Processes;

namespace DDVT.Toolset.Core.Tools;

/// <summary>Reads the publicly rendered Hybrik notes as a reference for Dolby tool versions.</summary>
internal static class DolbyHybrikVersions
{
    internal sealed record Reference(string Version, Uri Page);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Reference? _cached;
    private static DateTime _checked;

    internal static async Task<Reference?> CheckAsync(CancellationToken token)
    {
        await Gate.WaitAsync(token);
        try
        {
            if (DateTime.UtcNow - _checked < TimeSpan.FromHours(6)) return _cached;
            string? edge = new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe")
            }.FirstOrDefault(File.Exists);
            if (edge is null) return null;
            using var temp = TempArtifactRegistry.BeginOperation();
            async Task<string?> Render(string url, string profile)
            {
                var start = new ProcessStartInfo(edge) {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                foreach (string arg in new[] { "--headless=new", "--disable-gpu", "--no-first-run",
                    "--user-data-dir=" + Path.Combine(temp.DirectoryPath, profile),
                    "--virtual-time-budget=12000", "--dump-dom", url }) start.ArgumentList.Add(arg);
                using var process = Process.Start(start);
                if (process is null) return null;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                    await errors;
                    return process.ExitCode == 0 ? await output : null;
                }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                    token.ThrowIfCancellationRequested();
                    return null;
                }
            }
            string? index = await Render("https://professionalsupport.dolby.com/s/hybrik", "index");
            if (index is null) return null;
            var releases = Regex.Matches(index, @"Hybrik-1-(\d{3})-Release-Notes", RegexOptions.IgnoreCase)
                .Select(m => int.Parse(m.Groups[1].Value)).Distinct().OrderDescending().Take(8);
            foreach (int release in releases)
            {
                var page = new Uri($"https://professionalsupport.dolby.com/s/article/Hybrik-1-{release}-Release-Notes");
                string? html = await Render(page.AbsoluteUri, "release-" + release);
                if (html is null) continue;
                var match = Regex.Match(html, @"Dolby Vision Professional (?:Tools|Toolkit)\s+(?:to\s+)?v?(\d+\.\d+\.\d+)", RegexOptions.IgnoreCase);
                if (!match.Success) continue;
                _cached = new(match.Groups[1].Value, page);
                _checked = DateTime.UtcNow;
                return _cached;
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        { return null; }
        finally { Gate.Release(); }
    }
}
