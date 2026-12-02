using System;
using System.Collections.Generic;

namespace Dako.Core;

public sealed class FrameClock(Action<Action<TimeSpan>> subscribe, Action<Action<TimeSpan>> unsubscribe)
{
    private readonly HashSet<Action<TimeSpan>> clients = [];
    private readonly List<Action<TimeSpan>> snapshot = [];
    private TimeSpan? lastFrame;

    public int SubscriptionCount => clients.Count == 0 ? 0 : 1;
    public int ClientCount => clients.Count;

    public void Start(Action<TimeSpan> client)
    {
        if (clients.Add(client) && clients.Count == 1) subscribe(Tick);
    }

    public void Stop(Action<TimeSpan> client)
    {
        if (!clients.Remove(client) || clients.Count != 0) return;
        unsubscribe(Tick);
        lastFrame = null;
    }

    private void Tick(TimeSpan now)
    {
        if (now == lastFrame) return;
        lastFrame = now;
        snapshot.AddRange(clients);
        try
        {
            foreach (var client in snapshot)
                if (clients.Contains(client)) client(now);
        }
        finally { snapshot.Clear(); }
    }
}
