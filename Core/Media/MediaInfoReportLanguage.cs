using DDVT.Toolset.Core.Settings;
using DDVT.Toolset.Core.Tools;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;

namespace DDVT.Toolset.Core.Media;

internal static class MediaInfoReportLanguage
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private static readonly SemaphoreSlim DownloadGate = new(1);
    private static readonly ConcurrentDictionary<string, Lazy<Task>> Pending = new(StringComparer.OrdinalIgnoreCase);
    internal static bool Translate =>
        !bool.TryParse(AppSettings.LoadModule("Options")["TranslateMediaInfoReport"]?.ToString(), out bool enabled) || enabled;

    internal static string? SelectedCode => Translate &&
        !LanguageCatalog.Current.Code.Equals("en", StringComparison.OrdinalIgnoreCase)
            ? LanguageCatalog.Current.Code : null;

    internal static async Task<string?> ReadAsync(string path, string language, CancellationToken token)
    {
        string directory = Path.Combine(AppSettings.ExecutableDirectory, "languages", "MediaInfo");
        bool IsLocal() => File.Exists(Path.Combine(directory, language + ".csv")) ||
            (language.Contains('-') && File.Exists(Path.Combine(directory, language.Split('-')[0] + ".csv")));
        var download = Pending.GetOrAdd(language, code => new Lazy<Task>(() => Task.Run(async () =>
        {
            try { await EnsureAsync(code, null, CancellationToken.None); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
            { /* English remains available; retry on the next request or application start. */ }
            finally { Pending.TryRemove(code, out _); }
        }))).Value;
        if (!IsLocal())
        {
            try { await download.WaitAsync(TimeSpan.FromMilliseconds(100), token); }
            catch (TimeoutException) { return null; }
            if (!IsLocal()) return null;
        }
        using var session = await MediaInfoSession.OpenAsync(path, token, language);
        return await Task.Run(() => session.ReadNativeTextReport(token), token);
    }

    internal static async Task EnsureAsync(string language, string? version, CancellationToken token)
    {
        if (!Regex.IsMatch(language, @"^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$") ||
            language.Equals("en", StringComparison.OrdinalIgnoreCase)) return;
        if (version is null)
        {
            string? dll = new ToolLocator().Find("MediaInfo.dll");
            if (dll is null) return;
            var info = FileVersionInfo.GetVersionInfo(dll);
            if (info.FileMajorPart <= 0) return;
            version = info.FileBuildPart > 0
                ? $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}"
                : $"{info.FileMajorPart}.{info.FileMinorPart}";
        }
        string directory = Path.Combine(AppSettings.ExecutableDirectory, "languages", "MediaInfo");
        string file = Path.Combine(directory, language + ".csv");
        string stamp = file + ".version";
        await DownloadGate.WaitAsync(token);
        try
        {
            if (File.Exists(file) && File.Exists(stamp) &&
                (await File.ReadAllTextAsync(stamp, token)).Trim() == version) return;
            string sourceCode = language;
            Uri SourceUri(string code) => new($"https://raw.githubusercontent.com/MediaArea/MediaInfo/v{version}/Source/Resource/Plugin/Language/{code}.csv");
            byte[] bytes;
            try { bytes = await Http.GetByteArrayAsync(SourceUri(sourceCode), token); }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound && language.Contains('-'))
            {
                sourceCode = language.Split('-')[0];
                try { bytes = await Http.GetByteArrayAsync(SourceUri(sourceCode), token); }
                catch (HttpRequestException fallback) when (fallback.StatusCode == System.Net.HttpStatusCode.NotFound) { return; }
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            { return; }
            string header = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\r', '\n');
            if (bytes.Length > 2_000_000 ||
                !header.StartsWith("Language_ISO639;" + sourceCode + "\r", StringComparison.OrdinalIgnoreCase) &&
                !header.StartsWith("Language_ISO639;" + sourceCode + "\n", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid MediaInfo language table.");
            Directory.CreateDirectory(directory);
            string staged = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(staged, bytes, token);
                File.Move(staged, file, true);
                await File.WriteAllTextAsync(stamp, version, token);
            }
            finally { if (File.Exists(staged)) File.Delete(staged); }
        }
        finally { DownloadGate.Release(); }
    }
}
