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
    private const int MaximumIndexBytes = 32 * 1024;
    private static readonly object Storage = new();
    private readonly string directory = Path.Combine(Path.GetDirectoryName(legacyPath)!, "clipboard-items");
    private readonly Dictionary<Guid, EntryVersion> saved = [];
    private readonly HashSet<Guid> unread = [];
    private readonly HashSet<Guid> pendingDeletes = [];
    private Guid[] order = [];
    private bool? loaded;
    private bool needsInitialIndex;
    private string Index => Path.Combine(directory, "index.json");
    private string DeleteJournal => Path.Combine(directory, "pending-deletes.json");
    internal static string DefaultPath => Path.Combine(SettingsStore.LocalDirectoryPath, "clipboard.bin");

    internal bool HasUnreadItems
    {
        get { lock (Storage) return unread.Count > 0; }
    }

    internal List<ClipboardItem> Load()
    {
        lock (Storage)
        {
            loaded = false;
            needsInitialIndex = false;
            saved.Clear();
            unread.Clear();
            pendingDeletes.Clear();
            order = [];
            var entries = LoadCore();
            loaded = true;
            return entries;
        }
    }

    private List<ClipboardItem> LoadCore()
    {
        byte[] index;
        try { index = ReadBounded(Index, MaximumIndexBytes); }
        catch (FileNotFoundException) { return LoadLegacy(); }
        catch (DirectoryNotFoundException) { return LoadLegacy(); }

        order = JsonSerializer.Deserialize<Guid[]>(index)?.Distinct().ToArray()
            ?? throw new InvalidDataException("Clipboard index is invalid.");
        if (order.Contains(Guid.Empty))
            throw new InvalidDataException("Clipboard index contains an invalid item ID.");
        ReadPendingDeletes();
        try { CompletePendingDeletes(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { reportError(error); }
        var entries = new List<ClipboardItem>(order.Length);
        long bytes = 0;
        foreach (var id in order)
        {
            try
            {
                var item = ReadProtected<ClipboardItem>(ItemPath(id), MaximumItemBytes);
                if (item.Id != id || !IsValid(item))
                    throw new InvalidDataException("Clipboard item metadata is invalid.");
                var imageBytes = item.Image?.Length ?? 0;
                if (bytes + imageBytes > MaximumVaultBytes)
                    throw new InvalidDataException("Clipboard image budget exceeded.");
                item = item.WithHash();
                bytes += imageBytes;
                entries.Add(WithoutImage(item));
                saved.Add(id, Version(item));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or JsonException
                or InvalidDataException or NotSupportedException or FormatException)
            {
                unread.Add(id);
                reportError(new InvalidDataException($"Could not read clipboard item {id:N}.", error));
            }
        }
        return entries;
    }

    private List<ClipboardItem> LoadLegacy()
    {
        List<ClipboardItem> legacy;
        try { legacy = ReadProtected<List<ClipboardItem>>(legacyPath, MaximumVaultBytes); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            if (Directory.Exists(directory) && Directory.EnumerateFiles(directory, "*.bin").Any())
                throw new InvalidDataException("Clipboard items exist but their index is missing.", error);
            needsInitialIndex = true;
            return [];
        }
        var entries = legacy.Where(IsValid).GroupBy(item => item.Id).Select(group => group.First()).Take(80)
            .Select(item => item.WithHash()).ToList();
        SaveCore(entries);
        return entries.Select(WithoutImage).ToList();
    }

    internal void Save(IReadOnlyList<ClipboardItem> items, bool deleteUnread = false)
    {
        lock (Storage)
        {
            if (loaded is null)
                Load();
            if (loaded != true)
                throw new InvalidOperationException("Clipboard history must load successfully before it can be saved.");
            if (needsInitialIndex)
            {
                AtomicFile.Write(Index, "[]"u8.ToArray(), overwrite: false);
                needsInitialIndex = false;
            }
            SaveCore(items, deleteUnread);
        }
    }

    private void SaveCore(IReadOnlyList<ClipboardItem> items, bool deleteUnread = false)
    {
        var before = order;
        // Unread items are retained unless the user explicitly approves deleting them.
        var next = items.Select(item => item.Id).Where(id => !unread.Contains(id))
            .Concat(deleteUnread ? [] : before.Where(unread.Contains)).Distinct().ToArray();
        byte[]? index = null;
        if (!File.Exists(Index) || !next.SequenceEqual(before))
        {
            index = JsonSerializer.SerializeToUtf8Bytes(next);
            if (index.Length > MaximumIndexBytes)
                throw new InvalidDataException("Clipboard index exceeds its size limit.");
        }
        foreach (var item in items)
        {
            if (unread.Contains(item.Id))
                continue;
            var version = Version(item);
            if (saved.TryGetValue(item.Id, out var previous) && previous == version)
                continue;
            var serialized = JsonSerializer.SerializeToUtf8Bytes(ResolveImage(item));
            AtomicFile.Write(ItemPath(item.Id), ProtectedData.Protect(serialized, null, DataProtectionScope.CurrentUser));
            saved[item.Id] = version;
        }
        var retained = next.ToHashSet();
        var removals = saved.Keys.Concat(before).Where(id => !retained.Contains(id)).ToArray();
        if (removals.Any(id => !pendingDeletes.Contains(id)))
        {
            var journal = pendingDeletes.Concat(removals).Distinct().ToArray();
            var journalBytes = JsonSerializer.SerializeToUtf8Bytes(journal);
            if (journalBytes.Length > MaximumVaultBytes)
                throw new InvalidDataException("Clipboard deletion journal exceeds its size limit.");
            AtomicFile.Write(DeleteJournal, journalBytes);
            pendingDeletes.UnionWith(journal);
        }
        if (index is not null)
        {
            AtomicFile.Write(Index, index);
            order = next;
        }
        CompletePendingDeletes();
        if (File.Exists(legacyPath))
            File.Delete(legacyPath);
    }

    private void ReadPendingDeletes()
    {
        byte[] bytes;
        try { bytes = ReadBounded(DeleteJournal, MaximumVaultBytes); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        var ids = JsonSerializer.Deserialize<Guid[]>(bytes) ?? throw new InvalidDataException("Clipboard deletion journal is invalid.");
        if (ids.Contains(Guid.Empty))
            throw new InvalidDataException("Clipboard deletion journal contains an invalid item ID.");
        pendingDeletes.UnionWith(ids);
    }

    private void CompletePendingDeletes()
    {
        if (pendingDeletes.Count == 0) return;
        // The index is the commit point. A journal written before an interrupted index update cannot delete an indexed item.
        var retained = order.ToHashSet();
        foreach (var id in pendingDeletes.Where(id => !retained.Contains(id)))
        {
            File.Delete(ItemPath(id));
            saved.Remove(id);
            unread.Remove(id);
        }
        File.Delete(DeleteJournal);
        pendingDeletes.Clear();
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

    private static bool IsValid(ClipboardItem item) => item is not null && item.Id != Guid.Empty && item.Kind switch
    {
        ClipKind.Text => item.Text is { Length: > 0 and <= 65_536 },
        ClipKind.Files => item.Files is { Length: > 0 and <= 100 } && item.Files.All(path => !string.IsNullOrWhiteSpace(path))
            && item.Files.Sum(path => path.Length) <= 65_536,
        ClipKind.Image => item.Image is { Length: > 0 and <= 2 * 1024 * 1024 },
        _ => false
    };
}
