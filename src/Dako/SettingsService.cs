using System;

namespace Dako;

internal sealed class SettingsService : IDisposable
{
    private readonly LatestWriter<AppSettings> writer;
    internal SettingsService(SettingsStore store, Action<Exception> saveFailed) =>
        writer = new LatestWriter<AppSettings>(TimeSpan.FromMilliseconds(250), store.Persist, error =>
        {
            SettingsStore.Log(error);
            saveFailed(error);
        });

    internal void Queue(AppSettings local) => writer.Queue(local);
    public void Dispose() => writer.Dispose();
}
