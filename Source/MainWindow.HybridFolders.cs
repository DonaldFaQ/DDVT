using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;
using Microsoft.Win32;
using System.Globalization;
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool HybridBatchMode => Directory.Exists(InputPath.Text.Trim()) || Directory.Exists(HybridSource.Text.Trim());

    private void HybridBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        if (_sourceChangesLocked) return;
        var dialog = new OpenFolderDialog { Title = T("Select input folder") };
        if (dialog.ShowDialog(this) != true) return;
        var field = sender == HybridSourceFolder ? InputPath : HybridSource;
        bool sameFolder = string.Equals(field.Text.Trim(), dialog.FolderName, StringComparison.OrdinalIgnoreCase);
        field.Text = dialog.FolderName;
        if (sameFolder)
        {
            CheckHybridBatchNotice(newSelection: true);
            if (HybridTwoFolders) _ = OpenHybridPairingAsync(reopen: true);
        }
    }

    private static string[] HybridVideos(string path)
    {
        if (Directory.Exists(path))
            return Directory.GetFiles(path).Where(p => Path.GetExtension(p).ToLowerInvariant() is ".mkv" or ".mp4")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        return File.Exists(path) && Path.GetExtension(path).ToLowerInvariant() is ".mkv" or ".mp4" ? [path] : [];
    }

    private readonly HashSet<string> _hybridBatchExcluded = new(StringComparer.OrdinalIgnoreCase);
    private string? _hybridBatchSelectionKey;
    private void EnsureHybridBatchSelection()
    {
        string key = InputPath.Text.Trim() + "|" + HybridSource.Text.Trim();
        if (key == _hybridBatchSelectionKey) return;
        _hybridBatchSelectionKey = key;
        _hybridBatchExcluded.Clear();
    }
    private (string Source, string Donor)[] HybridPairs()
    {
        EnsureHybridBatchSelection();
        var all = AllHybridPairs();
        var duplicates = HybridTwoFolders ? HybridDuplicatePairSources(all) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return all.Where(p => !_hybridBatchExcluded.Contains(p.Source) && !duplicates.Contains(p.Source)).ToArray();
    }
    private (string Source, string Donor)[] AllHybridPairs()
    {
        if (HybridInputKindsConflict) return [];
        if (HybridTwoFolders)
            return HybridAssigned.OrderByDescending(p => p.Donor != null).Select(p => (p.Source.Path, p.Donor?.Path ?? "")).ToArray();
        string source = InputPath.Text.Trim(), donor = HybridSource.Text.Trim();
        try
        {
            var sources = HybridVideos(source);
            if (donor.Length == 0) return sources.Select(s => (s, "")).ToArray();
            var donors = HybridVideos(donor);
            if (!HybridBatchMode) return sources.Length == 1 && donors.Length == 1 ? [(source, donor)] : [];
            var sourceGroups = sources.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key!, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
            var donorGroups = donors.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key!, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
            return sourceGroups.Where(g => g.Value.Length == 1 && donorGroups.TryGetValue(g.Key, out var d) && d.Length == 1)
                .Select(g => (g.Value[0], donorGroups[g.Key][0]))
                .OrderBy(p => p.Item1, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return []; }
    }

    private string HybridInputFile(bool source)
    {
        if (!HybridBatchMode) return (source ? InputPath.Text : HybridSource.Text).Trim();
        var pairs = HybridPairs();
        return pairs.Length == 0 ? "" : source ? pairs[0].Source : pairs[0].Donor;
    }

    private async Task RunHybridBatchAsync()
    {
        if (_activeOperationCount > 0) return;
        var pairs = HybridPairs();
        string folder = HybridOutput.Text.Trim();
        if (!Directory.Exists(folder))
        {
            ToolMessageDialog.Show(this, "⚠ " + T("Check the file path"), T("Select output folder"), ToolMessageKind.Warning);
            return;
        }
        if (pairs.Length == 0 || !HasHybridAction || HybridTwoFolders && !HybridSelectedAssignmentsValid())
        {
            ToolMessageDialog.Show(this, "⚠ " + T("The selected options cannot be applied to this pair. See the Hybrid log for details."),
                T("Hybrid"), ToolMessageKind.Warning);
            return;
        }
        if (HybridHasDuplicateNames())
        {
            ToolMessageDialog.Show(this, T("Pair names and output file names must be unique."), T("Hybrid"), ToolMessageKind.Warning);
            return;
        }
        int delay = 0;
        // Batch frame delays and Active Area values come exclusively from the pair window.
        string Output(string source) => Path.Combine(folder, HybridBatchOutputName(source));
        var outputs = pairs.Select(p => Output(p.Source)).ToArray();
        if (outputs.Distinct(StringComparer.OrdinalIgnoreCase).Count() != outputs.Length)
        {
            ToolMessageDialog.Show(this, T("Output file names must be unique."), T("Hybrid"), ToolMessageKind.Warning);
            return;
        }
        var approved = ConfirmOutputFiles(outputs, pairs.SelectMany(p => new[] { p.Source, p.Donor }).ToArray());
        if (approved is null) return;
        try
        {
            int parallelism = DDVT.Toolset.Core.Settings.ProcessingSettings.BatchParallelism;
            var sizes = pairs.Select(p =>
            {
                var video = HybridAssigned.FirstOrDefault(a => string.Equals(a.Source.Path, p.Source, StringComparison.OrdinalIgnoreCase))?.Source.Video;
                long bytes = DiskSpaceCheck.VideoBytes(p.Source, video);
                return (Temp: bytes, Output: Output(p.Source), Bytes: checked(new FileInfo(p.Source).Length + (long)Math.Ceiling(bytes * .10)));
            }).ToArray();
            long tempBytes = sizes.OrderByDescending(s => s.Temp).Take(parallelism).Sum(s => s.Temp);
            var insufficient = DiskSpaceCheck.InsufficientOutputs(tempBytes, sizes.Select(s => (s.Output, s.Bytes)));
            if (insufficient is { } issue)
            {
                ToolMessageDialog.Show(this, "⚠ " + T("There is not enough free disk space to start this operation.\n\nLocation: {0}\nRequired: {1}\nAvailable: {2}\n\nFree up space or choose another output location and try again.",
                    issue.Path, FormatBytes(issue.Required), FormatBytes(issue.Available)), T("Insufficient disk space"), ToolMessageKind.Warning);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException or ArgumentException)
        {
            ToolMessageDialog.Show(this, "⚠ " + T("The free disk space could not be determined. Check access to the temporary and output folders before starting the operation."),
                T("Disk space check"), ToolMessageKind.Warning);
            return;
        }
        var log = new AnalysisDebugLog(InputPath.Text, "Hybrid", "Batch processing");
        var pairedSources = pairs.Select(p => p.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // In the assignment window only enabled pairs are processed. Donor files
        // and deliberately unselected pairs are not additional source failures.
        var unmatched = HybridTwoFolders ? Array.Empty<string>() :
            HybridVideos(InputPath.Text.Trim()).Where(p => !pairedSources.Contains(p)).ToArray();

        int completed = 0, skipped = unmatched.Length, failures = 0;
        using var operation = BeginCancelableOperation();
        var token = operation.Token;
        SetOperationRunning(true);
        HybridOptions.IsEnabled = false;
        HybridRunLog? report = null;
        try
        {
            ShowHybridBatchList(pairs);
            string inputFolder = Directory.Exists(InputPath.Text.Trim()) ? InputPath.Text.Trim() : HybridSource.Text.Trim();
            var activeReport = new HybridRunLog(inputFolder, pairs.Length);
            using var batchLogRoute = AnalysisDebugLog.RedirectTo(activeReport.Diagnostic);
            log.WriteFields("Batch processing", new Dictionary<string, string> { ["Selected pairs"] = pairs.Length.ToString() });
            foreach (string file in unmatched) activeReport.Diagnostic("Skipped", file + " · No matching metadata.");
            report = activeReport;
            WorkflowStatus(1, T("Analyzing Video …"), true);
            BeginBatchProcessStages("Hybrid", pairs.Select(p => p.Source));
            using var batchGate = new SemaphoreSlim(DDVT.Toolset.Core.Settings.ProcessingSettings.BatchParallelism);
            async Task ProcessPair(int index)
            {
                var pair = pairs[index];
                using var pairReport = activeReport.CreatePair(index + 1);
                using var pairLogRoute = AnalysisDebugLog.RedirectTo(pairReport.Diagnostic);
                var analyzer = new VideoAnalyzer(new ToolLocator(), new ProcessRunner(), "Hybrid");
                token.ThrowIfCancellationRequested();
                SetHybridBatchRow(index, T("Processing …"));
                try
                {
                    string output = Output(pair.Source);
                    pairReport.BeginPair(index + 1, pairs.Length, pair.Source, pair.Donor, output);

                var (_, source) = await Task.Run(() => _videoSession.GetDetachedAsync(analyzer, pair.Source, token), token);
                VideoAnalysisResult? donor = null;
                if (pair.Donor.Length > 0)
                    (_, donor) = await Task.Run(() => _videoSession.GetDetachedAsync(analyzer, pair.Donor, token), token);
                var assignment = HybridAssigned.FirstOrDefault(p => string.Equals(p.Source.Path, pair.Source, StringComparison.OrdinalIgnoreCase));
                var plan = PlanHybridPair(source, donor, assignment, delay);
                if (assignment is not null)
                {
                    static string DescribePairSetting(string? value, bool dv) => value switch
                    {
                        null => "Use global rules",
                        "Off" => "Off",
                        "Keep" => "Keep source video " + (dv ? "Dolby Vision" : "HDR10+"),
                        "Import" => "Use metadata video " + (dv ? "Dolby Vision" : "HDR10+"),
                        "GenerateSource" => "Generate from source video HDR10+",
                        "GenerateDonor" => "Generate from metadata video HDR10+",
                        _ => value
                    };
                    pairReport.Diagnostic("Pair setting · HDR10+", DescribePairSetting(assignment.HdrOverride, false));
                    pairReport.Diagnostic("Pair setting · Dolby Vision", DescribePairSetting(assignment.DvOverride, true));
                }
                foreach (var preference in plan.Preferences)
                    pairReport.Diagnostic("Preference applied · " + preference.Option, preference.Reason);
                foreach (var reset in plan.Resets)
                    pairReport.ResetOption(reset.Option, reset.Reason);
                if (plan.SkipReason is { } reason)
                {
                    Interlocked.Increment(ref skipped);
                    SetHybridBatchRow(index, T("Skipped"));
                    MarkProcessWarning("Hybrid", 1, pair.Source + ": " + reason);
                    pairReport.Result("Skipped: " + reason);
                    log.Write("Skipped", pair.Source + " · " + reason);
                    return;
                }
                if (!CheckOperationSpace([output], pair.Source))
                {
                    Interlocked.Increment(ref skipped);
                    SetHybridBatchRow(index, T("Skipped"));
                    pairReport.Result("Insufficient disk space.");
                    log.Write("Skipped", pair.Source + " · Insufficient disk space.");
                    return;
                }
                var measuredArea = assignment?.MeasuredArea ?? source.DetectedAreaValues;
                if (measuredArea is not null)
                    source = source with { DetectedAreaValues = measuredArea, DetectedActiveArea = FormatActiveAreaValue(measuredArea) };
                string dvDescription = plan.Dv switch
                {
                    DvChoice.Keep => "Keep source Dolby Vision",
                    DvChoice.Import => "Import metadata video Dolby Vision",
                    DvChoice.GenerateSource => "Generate from source HDR10+",
                    DvChoice.GenerateDonor => "Generate from metadata video HDR10+",
                    _ => "Do not retain source Dolby Vision"
                };
                string hdrDescription = plan.ImportHdr ? "Import metadata video HDR10+" :
                    plan.KeepHdr ? "Keep source HDR10+" : "Remove source HDR10+";
                pairReport.Analysis(source, donor, measuredArea, plan.Area, plan.SceneDelay,
                    plan.Delay, dvDescription, hdrDescription, plan.Fps, plan.Mux);
                await RunHybridFileAsync(pair.Source, pair.Donor, output, source, donor, plan.Delay, token,
                    approved.Contains(Path.GetFullPath(output)), assignment, pairReport.Step, pairReport.ResetOption, plan,
                    message => { if (!hybridFinishedRows.Contains(index)) { SetHybridBatchRow(index, message); } }, value => SetHybridBatchProgress(index, value));
                pairReport.Result("Completed successfully.");
                SetHybridBatchRow(index, T("Completed"));
                    Interlocked.Increment(ref completed);
                }
                catch (Exception ex) when (ex is not OperationCanceledException && !token.IsCancellationRequested)
                {
                    Interlocked.Increment(ref skipped);
                    Interlocked.Increment(ref failures);
                    SetHybridBatchRow(index, T("Failed"));
                    pairReport.Diagnostic("Error", DDVT.Toolset.Core.Settings.ProcessingSettings.DebugLogging ? ex.ToString() : ex.Message);
                    MarkProcessWarning("Hybrid", 1, pair.Source + ": " + ex.Message);
                    pairReport.Result("Processing failed. Error type: " + ex.GetType().Name);
                    log.Write("File result", pair.Source + Environment.NewLine + ex);
                }

            }
            async Task RunLimited(int index)
            {
                await batchGate.WaitAsync(token);
                try { await ProcessPair(index); }
                finally { SetBatchProcessPhase("Hybrid", pairs[index].Source, 3); batchGate.Release(); }
            }
            await Task.WhenAll(Enumerable.Range(0, pairs.Length).Select(RunLimited));
            activeReport.Finish(completed, skipped, skipped == 0 ? "Completed" : "Completed with skipped or failed pairs");
            log.WriteFields("Batch result", new Dictionary<string, string> { ["Completed"] = completed.ToString(), ["Skipped or failed"] = skipped.ToString() });
            log.Write("Operation finished", "Batch processing finished");
            WorkflowStatus(skipped == 0 ? 3 : 2, T("Folder processing complete"), error: skipped > 0);
            if (skipped > 0) SetOperationOutcome(false, "Hybrid");
            if (skipped > 0)
                ToolMessageDialog.Show(this, T("Skipped files: {0}", skipped), T("Hybrid"), ToolMessageKind.Warning);
            else SetOperationOutcome(true, "Hybrid");
        }
        catch (OperationCanceledException)
        {
            for (int i = 0; i < hybridBatchBadges.Count; i++)
            {
                if (hybridFinishedRows.Contains(i) || hybridBatchBadges[i].Parent is not System.Windows.Controls.Border border) continue;
                hybridBatchBadges[i].Text = T("Cancelled");
                ColorBatchBadge(border, hybridBatchBadges[i], "cancelled");
            }
            report?.Finish(completed, skipped, "Cancelled");
            WorkflowStatus(-1, T("Cancelled"));
        }
        catch (Exception ex)
        {
            report?.Finish(completed, skipped, "Failed: " + ex.GetType().Name);
            WorkflowStatus(1, ex.Message, error: true);
            SetOperationOutcome(false, "Hybrid");
            ToolMessageDialog.Show(this, ex.Message, T("Hybrid"), ToolMessageKind.Error);
        }
        finally
        {
            report?.Dispose();
            ResetHybridBatchNoticeTracking();
            HideHybridBatchList();
            RefreshHybridPairList();
            HybridOptions.IsEnabled = true;
            SetOperationRunning(false);
            EndBatchProcessStages("Hybrid");
            UpdateHybridAvailability();
        }
    }
}
