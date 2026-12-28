using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private CancellationTokenSource? _standaloneDolbyCheck;
    private string? _validatedStandaloneDolbyPath;

    private void CancelStandaloneDolbyCheck()
    {
        _standaloneDolbyCheck?.Cancel();
        _standaloneDolbyCheck = null;
        _validatedStandaloneDolbyPath = null;
    }

    // Validate the Dolby input even before a source video has been selected.
    private void ScheduleStandaloneDolbyCheck(string path)
    {
        CancelStandaloneDolbyCheck();
        InjectorRpuInfo.Visibility = Visibility.Collapsed;
        UpdateMkvToMp4SourceFrame();
        if (string.IsNullOrWhiteSpace(path)) return;
        var cancellation = new CancellationTokenSource();
        _standaloneDolbyCheck = cancellation;
        _ = CheckStandaloneDolbyAsync(path, cancellation);
    }

    private async Task CheckStandaloneDolbyAsync(string path, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        bool Current() => !token.IsCancellationRequested && _currentModule == "Injector" &&
            string.Equals(InjectorRpuPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase) &&
            !File.Exists(InputPath.Text.Trim());
        try
        {
            await Task.Delay(250, token);
            if (!Current()) return;
            if (!File.Exists(path) || !FileInputRules.IsDolbyVision(path))
                throw new InvalidDataException();
            var tools = new ToolLocator();
            var runner = new ProcessRunner();
            string extension = Path.GetExtension(path).ToLowerInvariant();
            string? profile;
            if (extension is ".hevc" or ".h265")
            {
                // Check the bitstream for an extractable RPU, including EL inputs.
                var (analysis, _) = await new RpuSampleAnalyzer(tools, runner).AnalyzeAsync(path, token);
                if (analysis is null)
                {
                    if (Current())
                    {
                        SetInputWarning(InjectorRpuWarning, null);
                        SetSourceInfoMessage(InjectorRpuInfo, T("No Dolby Vision RPU detected."));
                        InjectorRpuInfo.Visibility = Visibility.Visible;
                        UpdateMkvToMp4SourceFrame();
                        UpdateInjectorStartAvailability();
                    }
                    return;
                }
                profile = analysis?.Profile;
            }
            else if (extension == ".bin")
            {
                var analysis = await _videoSession.GetRpuAsync(new RpuAnalyzer(tools, runner), path, token);
                profile = analysis.Profile;
            }
            else
            {
                var analysis = await _videoSession.GetRpuAsync(path, async () =>
                {
                    using var operation = TempArtifactRegistry.BeginOperation();
                    string output = Path.Combine(operation.DirectoryPath, "validated.bin");
                    var dovi = tools.Find("dovi_tool.exe") ?? throw new FileNotFoundException(T("dovi_tool.exe was not found in the external tools directory."));
                    var result = await runner.RunAsync(dovi, ["generate", "--xml", path, "--rpu-out", output], cancellationToken: token);
                    if (!RpuAnalyzer.IsValidXmlGeneration(result, output)) throw new InvalidDataException();
                    return await new RpuAnalyzer(tools, runner).AnalyzeAsync(output, token, trackActivity: false);
                }, token);
                profile = analysis.Profile;
            }
            if (!int.TryParse(profile, out _)) throw new InvalidDataException();
            if (Current())
            {
                _validatedStandaloneDolbyPath = path;
                InjectorRpuInfo.Visibility = Visibility.Collapsed;
                SetInputWarning(InjectorRpuWarning, null);
                DetectedValueBadges.Render(InjectorRpuSummary, T("Dolby Vision Profile {0}", profile));
                InjectorRpuSummary.Visibility = Visibility.Visible;
                UpdateMkvToMp4SourceFrame();
                UpdateInjectorOptionGroups();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (FileNotFoundException ex) when (File.Exists(path))
        {
            if (Current()) SetInputWarning(InjectorRpuWarning, ex.Message);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            if (Current())
            {
                InjectorRpuSummary.Visibility = Visibility.Collapsed;
                SetInputWarning(InjectorRpuWarning, T("Please select a supported input ({0}).", "Dolby Vision · BIN / HEVC / H265 / XML"));
                UpdateInjectorInputModeVisibility();
                UpdateInjectorStartAvailability();
            }
        }
        finally
        {
            if (_standaloneDolbyCheck == cancellation) _standaloneDolbyCheck = null;
            cancellation.Dispose();
        }
    }
}
