using System.Text.Json;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Extracts HDR10+ from the base layer and reindexes it to the playlist.</summary>
internal static class BluRayHdr10PlusPlot
{
    internal static async Task<string> CreateJsonAsync(BluRayPlotTimeline timeline, ToolLocator tools,
        ProcessRunner runner, string work, CancellationToken token)
    {
        string output = Path.Combine(work, "playlist-hdr10plus.json");
        var scenes = new List<int>();
        long frameOffset = 0;
        using var file = File.Create(output);
        using var writer = new Utf8JsonWriter(file);
        writer.WriteStartObject();
        JsonElement? jsonInfo = null;
        writer.WritePropertyName("SceneInfo");
        writer.WriteStartArray();
        foreach (var part in timeline.Parts)
        {
            token.ThrowIfCancellationRequested();
            string jsonPath = Path.Combine(work, Guid.NewGuid().ToString("N") + ".json");
            await new Hdr10PlusStreamExtractor(tools, runner).ExtractAsync(part.Path, part.StreamIndex, jsonPath, token);
            using var input = File.OpenRead(jsonPath);
            using var json = await JsonDocument.ParseAsync(input, cancellationToken: token);
            if (jsonInfo is null && json.RootElement.TryGetProperty("JSONInfo", out var info)) jsonInfo = info.Clone();
            var frames = json.RootElement.GetProperty("SceneInfo");
            int? previousScene = null;
            int sceneFrame = 0, expected = part.First;
            foreach (var frame in frames.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                int index = frame.GetProperty("SequenceFrameIndex").GetInt32();
                if (index < part.First || index >= part.End) continue;
                if (index != expected++) throw new InvalidDataException(T("The Blu-ray playlist metadata could not be aligned with the video frames."));
                int originalScene = frame.GetProperty("SceneId").GetInt32();
                if (previousScene != originalScene)
                {
                    scenes.Add(checked((int)(frameOffset + index - part.First)));
                    previousScene = originalScene;
                    sceneFrame = 0;
                }
                writer.WriteStartObject();
                foreach (var property in frame.EnumerateObject())
                {
                    if (property.Name is "SequenceFrameIndex" or "SceneId" or "SceneFrameIndex") continue;
                    property.WriteTo(writer);
                }
                writer.WriteNumber("SequenceFrameIndex", frameOffset + index - part.First);
                writer.WriteNumber("SceneId", scenes.Count - 1);
                writer.WriteNumber("SceneFrameIndex", sceneFrame++);
                writer.WriteEndObject();
            }
            if (expected != part.End) throw new InvalidDataException(T("The Blu-ray playlist metadata could not be aligned with the video frames."));
            frameOffset += part.End - part.First;
        }
        writer.WriteEndArray();
        if (jsonInfo is { } infoValue)
        {
            writer.WritePropertyName("JSONInfo");
            infoValue.WriteTo(writer);
        }
        writer.WritePropertyName("SceneInfoSummary");
        writer.WriteStartObject();
        writer.WritePropertyName("SceneFirstFrameIndex");
        writer.WriteStartArray();
        foreach (int scene in scenes) writer.WriteNumberValue(scene);
        writer.WriteEndArray();
        writer.WritePropertyName("SceneFrameNumbers");
        writer.WriteStartArray();
        for (int i = 0; i < scenes.Count; i++)
            writer.WriteNumberValue((i + 1 < scenes.Count ? scenes[i + 1] : frameOffset) - scenes[i]);
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();
        await writer.FlushAsync(token);
        return output;
    }
}
