namespace Dako;

internal static class AtomicFile
{
    internal static void Write(string path, byte[] data, string? backup = null, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            if (backup is null)
                File.Move(temporary, path, overwrite);
            else if (File.Exists(path))
                File.Replace(temporary, path, backup);
            else
                File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
