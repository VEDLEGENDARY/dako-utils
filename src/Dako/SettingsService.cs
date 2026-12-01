using System;

namespace Dako;

internal sealed class SettingsService : IDisposable
{
    private readonly LatestWriter<AppSettings> writer;
    internal SettingsService(SettingsStore store) =>
        writer = new LatestWriter<AppSettings>(TimeSpan.FromMilliseconds(250), store.Persist, SettingsStore.Log);

    internal void Queue(AppSettings local) => writer.Queue(local);
    public void Dispose() => writer.Dispose();
}
