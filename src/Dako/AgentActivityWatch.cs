using System;
using System.Collections.Generic;
using System.Windows.Threading;

namespace Dako;

internal static class AgentActivityWatch
{
    internal static IDisposable Start(IEnumerable<string> paths, Dispatcher dispatcher, Action changed)
    {
        var watch = new DebouncedFileWatch(dispatcher, TimeSpan.FromMilliseconds(300), changed);
        foreach (var path in paths)
            watch.Watch(path, args => args.Name is { } name &&
                (name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains(".db", StringComparison.OrdinalIgnoreCase)), recursive: true);
        return watch;
    }
}
