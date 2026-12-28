using System.Text.Json;
using System.Text.Json.Nodes;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>
/// Native C# adapter for dovi_tool's RPU editor.
/// </summary>
public sealed class RpuEditor
{
    private readonly ToolLocator _tools;
    private readonly ProcessRunner _processes;

    public RpuEditor(ToolLocator tools, ProcessRunner processes)
    {
        _tools = tools;
        _processes = processes;
    }

    /// <summary>Combines compatible built-in edits into one dovi_tool editor pass.</summary>
    public Task<RpuEditResult> ApplyChangesAsync(string inputRpu, string outputRpu,
        ActiveArea? area = null, int delay = 0,
        (double Max, double Min, double Cll, double Fall)? level6 = null,
        bool fixSceneCuts = false, CancellationToken cancellationToken = default)
    {
        var config = new JsonObject();
        if (area is not null)
        {
            ValidateArea(area);
            config["active_area"] = JsonSerializer.SerializeToNode(new
            {
                presets = new[] { new { id = 0, left = area.Left, right = area.Right, top = area.Top, bottom = area.Bottom } },
                edits = new Dictionary<string, int> { ["all"] = 0 }
            });
        }
        if (delay < 0)
            config["remove"] = new JsonArray("0-" + (-(long)delay - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        else if (delay > 0)
            config["duplicate"] = JsonSerializer.SerializeToNode(new[] { new { source = 0, offset = 0, length = delay } });
        if (level6 is { } l6)
            config["level6"] = JsonSerializer.SerializeToNode(new
            {
                max_display_mastering_luminance = l6.Max,
                min_display_mastering_luminance = l6.Min,
                max_content_light_level = l6.Cll,
                max_frame_average_light_level = l6.Fall
            });
        if (fixSceneCuts)
        {
            // dovi_tool keeps removed entries in its indexed list while editing flags.
            long firstFrame = delay < 0 ? -(long)delay : 0;
            var cuts = new JsonObject { [$"{firstFrame}-{firstFrame}"] = true };
            if (delay > 0) cuts[$"1-{delay}"] = false;
            config["mode"] = 0;
            config["remove_cmv4"] = false;
            config["remove_mapping"] = false;
            config["scene_cuts"] = cuts;
        }
        if (config.Count == 0) throw new ArgumentException("No RPU changes were specified.");
        return EditAsync(inputRpu, outputRpu, config.ToJsonString(JsonOptions),
            false, "RPU edits", cancellationToken);
    }

    /// <summary>Applies active-area offsets using the original DDVT active_area preset.</summary>
    public Task<RpuEditResult> CropAsync(string inputRpu, string outputRpu, ActiveArea area,
        bool useLegacyRpuOutArgument = false, CancellationToken cancellationToken = default)
    {
        ValidateArea(area);
        var edit = new
        {
            active_area = new
            {
                presets = new[] { new { id = 0, left = area.Left, right = area.Right, top = area.Top, bottom = area.Bottom } },
                edits = new Dictionary<string, int> { ["all"] = 0 }
            }
        };
        return EditAsync(inputRpu, outputRpu, JsonSerializer.Serialize(edit, JsonOptions),
            useLegacyRpuOutArgument, "RPU active-area crop", cancellationToken);
    }

    /// <summary>
    /// Positive values duplicate frame zero; negative values remove the leading range.
    /// </summary>
    public Task<RpuEditResult> DelayAsync(string inputRpu, string outputRpu, int delayFrames,
        CancellationToken cancellationToken = default)
    {
        if (delayFrames == 0) throw new ArgumentOutOfRangeException(nameof(delayFrames), T("Delay must not be zero."));

        return ApplyChangesAsync(inputRpu, outputRpu, delay: delayFrames, cancellationToken: cancellationToken);
    }

    /// <summary>Edits Dolby Vision Level 6 mastering/content-light metadata.</summary>
    public Task<RpuEditResult> EditLevel6Async(string inputRpu, string outputRpu,
        double maxDisplayMasteringLuminance, double minDisplayMasteringLuminance,
        double maxContentLightLevel, double maxFrameAverageLightLevel,
        CancellationToken cancellationToken = default)
    {
        var edit = new
        {
            level6 = new
            {
                max_display_mastering_luminance = maxDisplayMasteringLuminance,
                min_display_mastering_luminance = minDisplayMasteringLuminance,
                max_content_light_level = maxContentLightLevel,
                max_frame_average_light_level = maxFrameAverageLightLevel
            }
        };
        return EditAsync(inputRpu, outputRpu, JsonSerializer.Serialize(edit, JsonOptions),
            false, "RPU Level 6 metadata edit", cancellationToken);
    }

    /// <summary>Sets frame zero as a scene cut; optionally clears the delayed leading range.</summary>
    public Task<RpuEditResult> FixSceneCutsAsync(string inputRpu, string outputRpu,
        int? positiveDelayFrames = null, CancellationToken cancellationToken = default)
    {
        if (positiveDelayFrames is <= 0)
            throw new ArgumentOutOfRangeException(nameof(positiveDelayFrames), T("A supplied delay must be positive."));

        var sceneCuts = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["0-0"] = true
        };
        if (positiveDelayFrames.HasValue)
            sceneCuts[$"1-{positiveDelayFrames.Value}"] = false;

        var edit = new { mode = 0, remove_cmv4 = false, remove_mapping = false, scene_cuts = sceneCuts };
        return EditAsync(inputRpu, outputRpu, JsonSerializer.Serialize(edit, JsonOptions),
            false, "RPU scene-cut correction", cancellationToken);
    }

    /// <summary>Applies a user-provided dovi_tool editor JSON file without changing its contents.</summary>
    public async Task<RpuEditResult> EditCustomJsonAsync(string inputRpu, string editJsonPath,
        string outputRpu, bool useLegacyRpuOutArgument = false,
        CancellationToken cancellationToken = default)
    {
        ValidateInput(inputRpu);
        if (!FileInputRules.IsJson(editJsonPath) || !File.Exists(editJsonPath))
            throw new FileNotFoundException(T("RPU editor JSON file was not found."), editJsonPath);

        // Parse before invoking the external tool so malformed JSON is reported clearly.
        using (JsonDocument.Parse(await File.ReadAllTextAsync(editJsonPath, cancellationToken))) { }
        return await RunEditorAsync(inputRpu, outputRpu, editJsonPath, useLegacyRpuOutArgument,
            "Custom RPU edit", cancellationToken);
    }

    private async Task<RpuEditResult> EditAsync(string inputRpu, string outputRpu, string json,
        bool useLegacyRpuOutArgument, string operation, CancellationToken cancellationToken)
    {
        ValidateInput(inputRpu);
        EnsureDistinctInputOutput(inputRpu, outputRpu);
        var outputFullPath = PrepareOutputPath(outputRpu);
        using var tempOperation = TempArtifactRegistry.BeginOperation();
        var tempJson = Path.Combine(tempOperation.DirectoryPath, "edit.json");
        try
        {
            await File.WriteAllTextAsync(tempJson, json, new System.Text.UTF8Encoding(false), cancellationToken);
            _processes.DebugLog?.WriteJsonFile(tempJson);
            return await RunEditorAsync(inputRpu, outputFullPath, tempJson, useLegacyRpuOutArgument,
                operation, cancellationToken);
        }
        finally
        {
            try { if (File.Exists(tempJson)) File.Delete(tempJson); } catch (IOException) { }
        }
    }

    private async Task<RpuEditResult> RunEditorAsync(string inputRpu, string outputRpu,
        string editJsonPath, bool useLegacyRpuOutArgument, string operation,
        CancellationToken cancellationToken)
    {
        ValidateInput(inputRpu);
        EnsureDistinctInputOutput(inputRpu, outputRpu);
        var outputFullPath = PrepareOutputPath(outputRpu);
        var doviTool = _tools.Find("dovi_tool.exe")
            ?? throw new FileNotFoundException(T("dovi_tool.exe was not found in the external tools directory."));

        var args = new List<string> { "editor", "-i", Path.GetFullPath(inputRpu), "-j", Path.GetFullPath(editJsonPath) };
        if (useLegacyRpuOutArgument)
        {
            args.Add("--rpu-out");
            args.Add(outputFullPath);
        }
        else
        {
            args.Add("-o");
            args.Add(outputFullPath);
        }

        var result = await _processes.RunAsync(doviTool, args,
            Path.GetDirectoryName(Path.GetFullPath(inputRpu)), cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidOperationException(T("The RPU edit could not be completed. Check the input RPU and edit settings."));
        if (!File.Exists(outputFullPath) || new FileInfo(outputFullPath).Length == 0)
            throw new InvalidDataException(T("{0} did not create a non-empty output RPU.", operation));

        return new RpuEditResult(Path.GetFullPath(inputRpu), outputFullPath, operation,
            new FileInfo(outputFullPath).Length, result.Duration, result.StandardOutput, result.StandardError);
    }

    private static void ValidateInput(string inputRpu)
    {
        if (string.IsNullOrWhiteSpace(inputRpu) || !File.Exists(inputRpu))
            throw new FileNotFoundException(T("Input RPU file was not found."), inputRpu);
        if (!string.Equals(Path.GetExtension(inputRpu), ".bin", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(T("Input must be an extracted .bin RPU file."), nameof(inputRpu));
        if (new FileInfo(inputRpu).Length == 0) throw new InvalidDataException(T("Input RPU file is empty."));
    }

    private static void EnsureDistinctInputOutput(string inputRpu, string outputRpu)
    {
        var inputFull = Path.GetFullPath(inputRpu);
        var outputFull = Path.GetFullPath(outputRpu);
        if (string.Equals(inputFull, outputFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(T("The output RPU must be a different file; the source RPU is never overwritten."));
    }

    private static string PrepareOutputPath(string outputRpu)
    {
        if (string.IsNullOrWhiteSpace(outputRpu)) throw new ArgumentException(T("Output RPU path is required."), nameof(outputRpu));
        var full = Path.GetFullPath(outputRpu);
        if (!string.Equals(Path.GetExtension(full), ".bin", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(T("Output must use the .bin extension."), nameof(outputRpu));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (File.Exists(full)) File.Delete(full);
        return full;
    }

    private static void ValidateArea(ActiveArea area)
    {
        if (!area.IsValid)
            throw new ArgumentOutOfRangeException(nameof(area), T("Active-area offsets must be non-negative."));
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
}

public sealed record RpuEditResult(
    string InputPath,
    string OutputPath,
    string Operation,
    long OutputSizeBytes,
    TimeSpan Duration,
    string StandardOutput,
    string StandardError);
