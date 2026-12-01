using System;
using System.Threading.Tasks;
using System.Windows;

namespace Dako;

internal abstract class IslandFeedPage : IIslandPage
{
    private readonly IslandFeedView view = new();
    private int revision;
    private bool active;
    private bool reading;
    private bool pending;
    private bool pendingRequest;

    public FrameworkElement View => view;

    public void Activate()
    {
        if (active)
            return;
        active = true;
        OnActivated();
        _ = RequestRefresh();
    }

    public void Deactivate()
    {
        if (!active)
            return;
        active = false;
        revision++;
        pending = pendingRequest = false;
        OnDeactivated();
    }

    protected virtual void OnActivated() { }
    protected virtual void OnDeactivated() { }
    protected abstract Task<IslandFeedContent> ReadAsync(bool requestAccess);
    protected abstract IslandFeedContent Error { get; }
    protected virtual void AfterRead(IslandFeedContent content) { }

    protected void Present(IslandFeedContent content) => view.Present(content);

    protected Task RequestRefresh(bool requestAccess = false)
    {
        if (!active)
            return Task.CompletedTask;
        pending = true;
        pendingRequest |= requestAccess;
        return reading ? Task.CompletedTask : DrainAsync();
    }

    private async Task DrainAsync()
    {
        reading = true;
        try
        {
            while (pending && active)
            {
                var current = revision;
                var request = pendingRequest;
                pending = pendingRequest = false;
                IslandFeedContent content;
                try { content = await ReadAsync(request); }
                catch (Exception error)
                {
                    SettingsStore.Log(error);
                    content = Error;
                }

                if (!active || current != revision)
                    continue;
                view.Present(content);
                AfterRead(content);
            }
        }
        finally { reading = false; }
    }
}
