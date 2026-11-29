using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Dako;

internal sealed record IslandDownload(string Name, bool InProgress, DateTime Updated)
{
    internal long? ReceivedBytes { get; init; }
    internal bool Active { get; init; } = InProgress;
    internal string DisplayName => InProgress && Path.GetExtension(Name).ToLowerInvariant() is ".crdownload" or ".part" or ".download"
        && Path.GetFileNameWithoutExtension(Name) is { Length: > 0 } expected ? expected : Name;
}
internal sealed record IslandDownloadScan(IReadOnlyList<IslandDownload> Items, bool FolderUnavailable);

internal static class IslandDownloads
{
    private static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");

    internal static string Folder()
    {
        var id = Downloads;
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var result) < 0)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        try { return Marshal.PtrToStringUni(result)!; }
        finally { Marshal.FreeCoTaskMem(result); }
    }

    internal static IslandDownloadScan Scan(string folder)
    {
        if (folder.Length == 0)
            return new([], false);
        try
        {
            var now = DateTime.UtcNow;
            var recentCutoff = now.AddDays(-1);
            var activeCutoff = now.AddHours(-1);
            var files = new DirectoryInfo(folder).EnumerateFiles()
                .Select(file => new IslandDownload(file.Name, IsInProgress(file.Name),
                    file.LastWriteTimeUtc) { ReceivedBytes = file.Length,
                        Active = IsInProgress(file.Name) && now - file.LastWriteTimeUtc < TimeSpan.FromSeconds(120) })
                .Where(file => file.Updated >= (file.InProgress ? activeCutoff : recentCutoff))
                .OrderByDescending(file => file.InProgress)
                .ThenByDescending(file => file.Updated)
                .ThenBy(file => file.Name, StringComparer.Ordinal)
                .Take(6).ToArray();
            return new(files, false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new([], true);
        }
    }

    internal static bool SameVisibleRows(IReadOnlyList<IslandDownload>? previous, IReadOnlyList<IslandDownload> current)
    {
        if (previous is null || previous.Count != current.Count)
            return false;
        for (int i = 0; i < current.Count; i++)
        {
            var oldFile = previous[i];
            var newFile = current[i];
            if (oldFile.Name != newFile.Name || oldFile.InProgress != newFile.InProgress ||
                oldFile.Active != newFile.Active || oldFile.ReceivedBytes != newFile.ReceivedBytes ||
                (!newFile.InProgress && oldFile.Updated != newFile.Updated))
                return false;
        }
        return true;
    }

    internal static string FormatBytes(long bytes)
    {
        double value = Math.Max(0, bytes);
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB", "EB"];
        int unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1000;
            unit++;
        }
        return value.ToString(unit == 0 ? "0" : "0.#", CultureInfo.CurrentCulture) + " " + units[unit];
    }

    internal static bool IsInProgress(string name) => Path.GetExtension(name).ToLowerInvariant()
        is ".crdownload" or ".part" or ".tmp" or ".download";

    internal static bool IsCompletionRename(string oldName, string newName) =>
        IsInProgress(oldName) && !Path.GetExtension(oldName).Equals(".tmp", StringComparison.OrdinalIgnoreCase)
        && !IsInProgress(newName);

    internal static bool TryReveal(string path)
    {
        if (!File.Exists(path))
            return false;
        try
        {
            using var explorer = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            return explorer is not null;
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            SettingsStore.Log(error);
            return false;
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
