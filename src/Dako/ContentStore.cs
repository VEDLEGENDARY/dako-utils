using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dako;

internal sealed class ContentStore(string path)
{
    private static readonly string[] Keys = [nameof(AppSettings.ScratchNotes), nameof(AppSettings.ShelfItems),
        nameof(AppSettings.TextSnippets)];
    private JsonObject? persisted;

    internal void ReadInto(JsonObject settings)
    {
        if (!File.Exists(path))
            return;
        var content = JsonNode.Parse(File.ReadAllBytes(path)) as JsonObject
            ?? throw new InvalidDataException("Expected a user content object.");
        if (content["Version"]?.GetValue<int>() != 1)
            throw new InvalidDataException("Unsupported user content version.");
        foreach (var key in Keys)
            if (content.ContainsKey(key))
                settings[key] = content[key]?.DeepClone();
        persisted = content;
    }

    internal void SaveAndRemoveFrom(JsonObject settings)
    {
        var current = new JsonObject { ["Version"] = 1 };
        foreach (var key in Keys)
        {
            current[key] = settings[key]?.DeepClone();
            settings.Remove(key);
        }
        if (JsonNode.DeepEquals(current, persisted))
            return;
        AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(current));
        persisted = current;
    }
}
