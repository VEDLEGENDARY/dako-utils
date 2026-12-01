using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dako;

internal sealed class ContentStore(string path)
{
    private static readonly string[] Keys = [nameof(AppSettings.ScratchNotes), nameof(AppSettings.ShelfItems),
        nameof(AppSettings.TextSnippets)];
    private JsonObject? persisted;

    internal static IEnumerable<string> ContentKeys => Keys;
    internal string BackupPath => path + ".bak";

    internal void ReadInto(JsonObject settings)
    {
        persisted = null;
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            try { File.GetAttributes(BackupPath); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }
            throw new InvalidDataException("The user content file is missing and a backup exists.", error);
        }
        var content = JsonNode.Parse(bytes) as JsonObject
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
        var unchanged = JsonNode.DeepEquals(current, persisted);
        if (unchanged && File.Exists(BackupPath))
            return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(current);
        if (unchanged || persisted is null && !File.Exists(BackupPath))
            AtomicFile.Write(BackupPath, bytes);
        if (unchanged)
            return;
        AtomicFile.Write(path, bytes, BackupPath);
        persisted = current;
    }
}
