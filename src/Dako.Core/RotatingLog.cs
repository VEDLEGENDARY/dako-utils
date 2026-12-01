namespace Dako;

internal sealed class RotatingLog(string path, int limit)
{
    private readonly object gate = new();

    internal void Append(byte[] entry)
    {
        if (entry.Length > limit)
            throw new ArgumentOutOfRangeException(nameof(entry));
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            if (File.Exists(path) && new FileInfo(path).Length + entry.Length > limit)
                Rotate();
            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            stream.Write(entry);
        }
    }

    private void Rotate()
    {
        var archive = path + ".1";
        if (new FileInfo(path).Length <= limit)
        {
            File.Move(path, archive, overwrite: true);
            return;
        }
        var latest = new byte[limit];
        using (var current = File.OpenRead(path))
        {
            current.Seek(-limit, SeekOrigin.End);
            current.ReadExactly(latest);
        }
        AtomicFile.Write(archive, latest);
        File.Delete(path);
    }
}
