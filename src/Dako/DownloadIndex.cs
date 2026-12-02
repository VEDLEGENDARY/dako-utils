using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Dako;

internal sealed class DownloadIndex
{
    private readonly Dictionary<string, IslandDownload> files = new(StringComparer.OrdinalIgnoreCase);
    private string? currentFolder;
    private static readonly IComparer<IslandDownload> Priority = Comparer<IslandDownload>.Create((a, b) =>
    {
        int kind = b.InProgress.CompareTo(a.InProgress);
        if (kind != 0) return kind;
        int recent = b.Updated.CompareTo(a.Updated);
        return recent != 0 ? recent : StringComparer.Ordinal.Compare(a.Name, b.Name);
    });

    internal IslandDownloadScan Update(string folder, bool rebuild, IReadOnlyList<string> changedPaths, DateTime utcNow)
    {
        if (string.IsNullOrEmpty(folder))
        {
            files.Clear();
            currentFolder = null;
            return new([], false);
        }
        try
        {
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (rebuild || !string.Equals(currentFolder, folder, StringComparison.OrdinalIgnoreCase))
            {
                currentFolder = folder;
                files.Clear();
                foreach (var item in new DirectoryInfo(folder).EnumerateFiles())
                    Read(item);
            }
            else
            {
                foreach (var path in changedPaths)
                {
                    var file = new FileInfo(path);
                    if (!string.Equals(file.DirectoryName, folder, StringComparison.OrdinalIgnoreCase))
                        continue;
                    Read(file);
                }
            }
            return new(Rank(files.Values, utcNow), false);
        }
        catch (Exception error) when (error is DirectoryNotFoundException or PathTooLongException or
            UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            currentFolder = null;
            return new([], true);
        }
        catch (IOException)
        {
            currentFolder = null;
            throw;
        }
    }

    internal static IslandDownload[] Rank(IEnumerable<IslandDownload> files, DateTime now)
    {
        var recentCutoff = now.AddDays(-1);
        var activeCutoff = now.AddHours(-1);
        var pendingCutoff = now.AddMinutes(-2);
        return TopResults.Select(files.Where(file => file.Updated > (file.InProgress ? activeCutoff : recentCutoff))
            .Select(file => file with { Active = file.InProgress && file.Updated > pendingCutoff }), 6, Priority);
    }

    private void Read(FileInfo file)
    {
        try
        {
            files[file.Name] = new IslandDownload(file.Name, IslandDownloads.IsInProgress(file.Name), file.LastWriteTimeUtc)
                { ReceivedBytes = file.Length };
        }
        catch (FileNotFoundException) { files.Remove(file.Name); }
    }
}
