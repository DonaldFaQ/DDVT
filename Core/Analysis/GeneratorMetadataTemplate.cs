using System.Text.Json;
using System.Text.Json.Nodes;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

internal static class GeneratorMetadataTemplate
{
    // Match the neutral CMv4 trim template used by DoVi Scripts. A supplied
    // template may customize the metadata blocks; length always comes from the
    // actual mezzanine sent to CM Analyze.
    internal static async Task TransferAsync(string rpu, string directory, long frames,
        int display, string? templatePath, Func<string, List<string>, Task> run, CancellationToken token, bool transferL9 = false)
    {
        int target = display % 2 == 0 ? 24 : 25;
        int primary = display % 2 == 0 ? 0 : 2;
        static object Trim(int index) => new
        {
            Level8 = new
            {
                target_display_index = index, trim_slope = 2048, trim_offset = 2048,
                trim_power = 2048, trim_chroma_weight = 2048,
                trim_saturation_gain = 2048, ms_weight = 2048
            }
        };
        JsonObject template;
        if (templatePath is not null)
        {
            if (!File.Exists(templatePath)) throw new FileNotFoundException(T("Source file not found: {0}", templatePath));
            template = JsonNode.Parse(await File.ReadAllTextAsync(templatePath, token)) as JsonObject
                ?? throw new InvalidDataException(T("Invalid Dolby Vision trim template."));
            if (template["cm_version"]?.ToString() != "V40" ||
                template["default_metadata_blocks"] is not JsonArray blocks ||
                !blocks.Any(b => b?["Level8"] is JsonObject) ||
                !blocks.Any(b => b?["Level10"] is JsonObject))
                throw new InvalidDataException(T("The trim template must contain CMv4 Level 8 and Level 10 blocks."));
            if (transferL9 && !blocks.Any(b => b?["Level9"] is JsonObject))
                throw new InvalidDataException(T("Invalid Dolby Vision trim template."));
            template["length"] = frames;
        }
        else
        {
            template = JsonSerializer.SerializeToNode(new
            {
                cm_version = "V40", length = frames,
                default_metadata_blocks = new object[]
                {
                    new { Level2 = new { target_max_pq = 2081 } },
                    new { Level2 = new { target_max_pq = 2851 } },
                    new { Level2 = new { target_max_pq = 3079 } },
                    new { Level3 = new { } }, Trim(1), Trim(target),
                    new { Level9 = new { source_primary_index = primary } },
                    new { Level10 = new { target_display_index = target, target_max_pq = 2547,
                        target_min_pq = 0, target_primary_index = primary } }
                }
            })!.AsObject();
        }
        string config = Path.Combine(directory, "trim-template.json");
        string source = Path.Combine(directory, "trim-template.bin");
        string edit = Path.Combine(directory, "trim-transfer.json");
        string output = Path.Combine(directory, "trimmed.bin");
        await File.WriteAllTextAsync(config, template.ToJsonString(), token);
        await run("dovi_tool.exe", ["generate", "-j", config, "-o", source]);
        await File.WriteAllTextAsync(edit, JsonSerializer.Serialize(new
        {
            source_rpu = source, rpu_levels = transferL9 ? new[] { 8, 9, 10 } : new[] { 8, 10 }, allow_cmv4_transfer = true
        }), token);
        await run("dovi_tool.exe", ["editor", "-i", rpu, "-j", edit, "-o", output]);
        File.Move(output, rpu, true);
    }

    internal static async Task ValidateFinalRpuAsync(string rpu, string directory, Func<string, List<string>, Task> run)
    {
        string xml = Path.Combine(directory, "final-validation.xml");
        await run("dovi_meta.exe", ["convert", rpu, xml]);
        await run("metafier.exe", ["--validate", "--with-lift", xml]);
    }

    internal static async Task TransferToOriginalAsync(string generated, string original, string directory,
        long frames, ToolLocator tools, ProcessRunner runner, Func<string, List<string>, Task> run, CancellationToken token)
    {
        if (!File.Exists(original) || !Path.GetExtension(original).Equals(".bin", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(T("Select an original RPU BIN file."));
        var metadata = await new RpuAnalyzer(tools, runner).AnalyzeAsync(original, token, trackActivity: false);
        if (metadata.FrameCount != frames)
            throw new InvalidDataException(T("The original RPU frame count differs from the generated video."));
        string config = Path.Combine(directory, "original-transfer.json");
        string result = Path.Combine(directory, "original-transferred.bin");
        await File.WriteAllTextAsync(config, JsonSerializer.Serialize(new
        {
            source_rpu = generated, rpu_levels = new[] { 1, 2, 3, 5, 8, 9, 10 }, allow_cmv4_transfer = true
        }), token);
        await run("dovi_tool.exe", ["editor", "-i", original, "-j", config, "-o", result]);
        var output = await new RpuAnalyzer(tools, runner).AnalyzeAsync(result, token, trackActivity: false);
        if (output.FrameCount != frames)
            throw new InvalidDataException(T("The generated RPU frame count differs from the video."));
        File.Move(result, generated, true);
    }

    internal static async Task RemoveL2Async(string xml, string output,
        Func<string, List<string>, Task> run, CancellationToken token)
    {
        try
        {
            await run("metafier.exe", ["-o", output, "--remove-trim", "L2,27,28,48,49", xml]);
            if (File.Exists(output) && new FileInfo(output).Length > 0) return;
        }
        catch (IOException) { }
        token.ThrowIfCancellationRequested();
        await GeneratorXmlEdits.RemoveL2TrimsAsync(xml, output, [27, 28, 48, 49], token);
    }
}
