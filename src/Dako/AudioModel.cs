using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Dako;

internal static class AudioModel
{
    private static readonly StateSource<AudioSnapshot?> Source = new(null,
        publish => new Observation(Dispatcher.CurrentDispatcher, publish), SettingsStore.Log);
    internal static AudioSnapshot? Current => Source.Current;
    internal static IDisposable Watch(Action<AudioSnapshot?> changed) => Source.Watch(changed);

    private sealed class Observation : IDisposable
    {
        private readonly Dispatcher ui;
        private readonly Action<AudioSnapshot?> publish;
        private readonly Thread thread;
        private volatile Dispatcher? worker;
        private volatile bool disposed;
        private int queued;
        private int resetDevices = 1;
        private int resetSessions = 1;
        private AudioService? reader;
        private MMDeviceEnumerator? devices;
        private EndpointEvents? endpointEvents;
        private readonly List<(MMDevice Device, AudioEndpointVolume Volume, AudioSessionManager? Sessions)> endpoints = [];
        private readonly List<AudioSessionControl> sessions = [];
        private readonly SessionEvents sessionEvents;
        private AudioSnapshot? previous;

        internal Observation(Dispatcher ui, Action<AudioSnapshot?> publish)
        {
            this.ui = ui;
            this.publish = publish;
            sessionEvents = new SessionEvents(RequestRead, SessionsChanged);
            thread = new Thread(Run) { IsBackground = true, Name = "Dako Audio" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        private void Run()
        {
            worker = Dispatcher.CurrentDispatcher;
            try
            {
                if (disposed)
                    return;
                reader = new AudioService();
                devices = new MMDeviceEnumerator();
                endpointEvents = new EndpointEvents(() =>
                {
                    Interlocked.Exchange(ref resetDevices, 1);
                    RequestRead();
                });
                devices.RegisterEndpointNotificationCallback(endpointEvents);
                RequestRead();
                if (!disposed)
                    Dispatcher.Run();
            }
            catch (Exception error) { SettingsStore.Log(error); }
            finally
            {
                worker = null;
                ClearEndpoints();
                if (devices is not null && endpointEvents is not null)
                    Safe(() => devices.UnregisterEndpointNotificationCallback(endpointEvents));
                Safe(() => devices?.Dispose());
                Safe(() => reader?.Dispose());
            }
        }

        private void RequestRead()
        {
            if (disposed || worker is not { HasShutdownStarted: false } dispatcher || Interlocked.Exchange(ref queued, 1) != 0)
                return;
            dispatcher.InvokeAsync(Read, DispatcherPriority.Background);
        }

        private void Read()
        {
            Interlocked.Exchange(ref queued, 0);
            if (disposed || reader is null || devices is null)
                return;
            try
            {
                if (Interlocked.Exchange(ref resetDevices, 0) != 0)
                {
                    ClearEndpoints();
                    foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active))
                    {
                        try
                        {
                            var volume = device.AudioEndpointVolume;
                            AudioSessionManager? manager = device.DataFlow == DataFlow.Render ? device.AudioSessionManager : null;
                            if (manager is not null)
                                manager.OnSessionCreated += SessionCreated;
                            volume.OnVolumeNotification += EndpointVolume;
                            endpoints.Add((device, volume, manager));
                        }
                        catch (System.Runtime.InteropServices.COMException) { device.Dispose(); }
                    }
                    Interlocked.Exchange(ref resetSessions, 1);
                }
                if (Interlocked.Exchange(ref resetSessions, 0) != 0)
                {
                    ClearSessions();
                    foreach (var (_, _, manager) in endpoints)
                    {
                        if (manager is null) continue;
                        Safe(() =>
                        {
                            manager.RefreshSessions();
                            var collection = manager.Sessions;
                            for (int index = 0; index < collection.Count; index++)
                            {
                                var session = collection[index];
                                sessions.Add(session);
                                Safe(() => session.RegisterEventClient(sessionEvents));
                            }
                        });
                    }
                }
                var value = reader.Read();
                if (previous is { } old && old.DefaultOutput == value.DefaultOutput && old.DefaultInput == value.DefaultInput &&
                    old.Outputs.SequenceEqual(value.Outputs) && old.Inputs.SequenceEqual(value.Inputs) && old.Apps.SequenceEqual(value.Apps))
                    return;
                previous = value;
                ui.InvokeAsync(() => { if (!disposed) publish(value); }, DispatcherPriority.Background);
            }
            catch (Exception error) { SettingsStore.Log(error); }
        }

        private void EndpointVolume(AudioVolumeNotificationData data) => RequestRead();
        private void SessionCreated(object sender, IAudioSessionControl session) => SessionsChanged();
        private void SessionsChanged()
        {
            Interlocked.Exchange(ref resetSessions, 1);
            RequestRead();
        }

        private void ClearSessions()
        {
            foreach (var session in sessions)
            {
                Safe(() => session.UnRegisterEventClient(sessionEvents));
                Safe(session.Dispose);
            }
            sessions.Clear();
        }

        private void ClearEndpoints()
        {
            ClearSessions();
            foreach (var (device, volume, manager) in endpoints)
            {
                if (manager is not null)
                    manager.OnSessionCreated -= SessionCreated;
                volume.OnVolumeNotification -= EndpointVolume;
                Safe(device.Dispose);
            }
            endpoints.Clear();
        }

        private static void Safe(Action action)
        {
            try { action(); }
            catch (Exception error) { SettingsStore.Log(error); }
        }

        public void Dispose()
        {
            disposed = true;
            worker?.BeginInvokeShutdown(DispatcherPriority.Send);
        }
    }

    private sealed class EndpointEvents(Action topologyChanged) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string id, DeviceState state) => topologyChanged();
        public void OnDeviceAdded(string id) => topologyChanged();
        public void OnDeviceRemoved(string id) => topologyChanged();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id) => topologyChanged();
        public void OnPropertyValueChanged(string id, PropertyKey key) => topologyChanged();
    }

    private sealed class SessionEvents(Action changed, Action topologyChanged) : IAudioSessionEventsHandler
    {
        public void OnVolumeChanged(float volume, bool muted) => changed();
        public void OnDisplayNameChanged(string name) => changed();
        public void OnIconPathChanged(string path) => changed();
        public void OnChannelVolumeChanged(uint count, IntPtr values, uint index) => changed();
        public void OnGroupingParamChanged(ref Guid group) => changed();
        public void OnStateChanged(AudioSessionState state) => changed();
        public void OnSessionDisconnected(AudioSessionDisconnectReason reason) => topologyChanged();
    }
}
