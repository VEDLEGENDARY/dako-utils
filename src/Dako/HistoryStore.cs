using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace Dako;

internal sealed class HistoryStore(string legacyPath, Action<Exception> reportError)
{
    private const int MaximumVaultBytes = 32 * 1024 * 1024;
    private const int MaximumItemBytes = 3 * 1024 * 1024;
    private static readonly object Storage = new();
    private readonly string directory = Path.Combine(Path.GetDirectoryName(legacyPath)!, "clipboard-items");
    private readonly Dictionary<Guid, EntryVersion> saved = [];
    private Guid[] order = [];
    private string Index => Path.Combine(directory, "index.json");
    internal static string DefaultPath => Path.Combine(SettingsStore.LocalDirectoryPath, "clipboard.bin");

    internal List<ClipboardItem> Load()
    {
        lock (Storage)
            return LoadCore();
    }

    private List<ClipboardItem> LoadCore()
    {
        if (!File.Exists(Index))
        {
            if (!File.Exists(legacyPath))
                return [];
            var legacy = ReadProtected<List<ClipboardItem>>(legacyPath, MaximumVaultBytes)
                .Where(IsValid).GroupBy(item => item.Id).Select(group => group.First()).Take(80)
                .Select(item => item.WithHash()).ToList();
            Save(legacy);
            return legacy.Select(WithoutImage).ToList();
        }

        order = JsonSerializer.Deserialize<Guid[]>(ReadBounded(Index, 32 * 1024))?.Distinct().Take(80).ToArray()
            ?? throw new InvalidDataException("Clipboard index is invalid.");
        var entries = new List<ClipboardItem>(order.Length);
        long bytes = 0;
        foreach (var id in order)
        {
            try
            {
                var item = ReadProtected<ClipboardItem>(ItemPath(id), MaximumItemBytes);
                if (item.Id != id || !IsValid(item))
                    throw new InvalidDataException("Clipboard item metadata is invalid.");
                bytes += item.Image?.Length ?? 0;
                if (bytes > MaximumVaultBytes)
                    throw new InvalidDataException("Clipboard image budget exceeded.");
                item = item.WithHash();
                entries.Add(WithoutImage(item));
                saved.Add(id, Version(item));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or JsonException
                or InvalidDataException or NotSupportedException or FormatException)
            {
                reportError(new InvalidDataException($"Could not read clipboard item {id:N}.", error));
            }
        }
        return entries;
    }

    internal void Save(IReadOnlyList<ClipboardItem> items)
    {
        lock (Storage)
            SaveCore(items);
    }

    private void SaveCore(IReadOnlyList<ClipboardItem> items)
    {
        var before = order;
        var next = items.Select(item => item.Id).ToArray();
        foreach (var item in items)
        {
            var version = Version(item);
            if (saved.TryGetValue(item.Id, out var previous) && previous == version)
                continue;
            var serialized = JsonSerializer.SerializeToUtf8Bytes(ResolveImage(item));
            AtomicFile.Write(ItemPath(item.Id), ProtectedData.Protect(serialized, null, DataProtectionScope.CurrentUser));
            saved[item.Id] = version;
        }
        if (!File.Exists(Index) || !next.SequenceEqual(order))
        {
            AtomicFile.Write(Index, JsonSerializer.SerializeToUtf8Bytes(next));
            order = next;
        }
        var retained = next.ToHashSet();
        foreach (var id in saved.Keys.Concat(before).Where(id => !retained.Contains(id)).Distinct().ToArray())
        {
            File.Delete(ItemPath(id));
            saved.Remove(id);
        }
        if (File.Exists(legacyPath))
            File.Delete(legacyPath);
    }

    private string ItemPath(Guid id) => Path.Combine(directory, id.ToString("N") + ".bin");

    internal ClipboardItem ResolveImage(ClipboardItem item)
    {
        if (item.Kind != ClipKind.Image || item.Image is not null)
            return item;
        ClipboardItem savedItem;
        lock (Storage)
            savedItem = ReadProtected<ClipboardItem>(ItemPath(item.Id), MaximumItemBytes);
        if (savedItem.Id != item.Id || savedItem.Kind != ClipKind.Image || !IsValid(savedItem))
            throw new InvalidDataException("The image is unavailable.");
        return item with { Image = savedItem.Image };
    }

    private static ClipboardItem WithoutImage(ClipboardItem item) => item.Image is null ? item : item with { Image = null };
    private static EntryVersion Version(ClipboardItem item) => new(item.Time, item.Pinned, item.Hash);
    private readonly record struct EntryVersion(DateTimeOffset Time, bool Pinned, string Hash);

    private static T ReadProtected<T>(string path, int limit) =>
        JsonSerializer.Deserialize<T>(ProtectedData.Unprotect(ReadBounded(path, limit), null, DataProtectionScope.CurrentUser))
            ?? throw new InvalidDataException("Clipboard data is invalid.");

    private static byte[] ReadBounded(string path, int limit)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > limit)
            throw new InvalidDataException("Clipboard file exceeds its size limit.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static bool IsValid(ClipboardItem item) => item.Id != Guid.Empty && item.Kind switch
    {
        ClipKind.Text => item.Text is { Length: > 0 and <= 65_536 },
        ClipKind.Files => item.Files is { Length: > 0 and <= 100 } && item.Files.All(path => !string.IsNullOrWhiteSpace(path))
            && item.Files.Sum(path => path.Length) <= 65_536,
        ClipKind.Image => item.Image is { Length: > 0 and <= 2 * 1024 * 1024 },
        _ => false
    };
}
