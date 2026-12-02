using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Dako;

internal sealed record AudioEndpoint(string Id, string Name, float Volume, bool Muted, bool Headphones = false);
internal sealed record AudioApp(string Id, string Name, float Volume, bool Muted, string Sessions = "");
internal sealed record AppRoute(string? Endpoint, bool Mixed);
internal sealed record AudioSnapshot(AudioEndpoint[] Outputs, AudioEndpoint[] Inputs, string? DefaultOutput,
    string? DefaultInput, AudioApp[] Apps)
{
    internal bool? MicrophonesMuted => Inputs.Length == 0 ? null : Inputs.All(input => input.Muted);
}

internal sealed class AudioService : IDisposable
{
    private readonly MMDeviceEnumerator devices = new();
    private readonly Dictionary<string, bool> mutedByDako = new(StringComparer.OrdinalIgnoreCase);

    internal AudioSnapshot Read()
    {
        var outputs = Endpoints(DataFlow.Render);
        var inputs = Endpoints(DataFlow.Capture);
        var sessions = new List<AudioApp>();
        VisitSessions(outputs, (session, id, name) =>
        {
            var volume = session.SimpleAudioVolume;
            sessions.Add(new(id, name, volume.Volume, volume.Mute, session.GetSessionInstanceIdentifier));
        });
        var apps = sessions.GroupBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First() with
            {
                Muted = group.All(item => item.Muted),
                Sessions = string.Join("\n", group.Select(item => item.Sessions).Order(StringComparer.Ordinal))
            })
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        return new(outputs, inputs, Default(DataFlow.Render), Default(DataFlow.Capture), apps);
    }

    internal AudioEndpoint[] Endpoints(DataFlow flow)
    {
        var endpoints = new List<AudioEndpoint>();
        foreach (var device in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            using (device)
            {
                try
                {
                    var volume = device.AudioEndpointVolume;
                    var name = device.FriendlyName;
                    endpoints.Add(new(device.ID, name, volume.MasterVolumeLevelScalar, volume.Mute,
                        flow == DataFlow.Render && IsHeadphone(device, name)));
                }
                catch (System.Runtime.InteropServices.COMException) { }
            }
        }
        return endpoints.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static bool IsHeadphone(MMDevice device, string name)
    {
        try
        {
            var form = device.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor]?.Value;
            if (form is uint value && value < 10)
                return value is 3 or 5;
        }
        catch (System.Runtime.InteropServices.COMException) { }
        return name.Contains("headphone", StringComparison.OrdinalIgnoreCase) || name.Contains("headset", StringComparison.OrdinalIgnoreCase);
    }

    internal string? Default(DataFlow flow)
    {
        if (!devices.HasDefaultAudioEndpoint(flow, Role.Multimedia))
            return null;
        using var device = devices.GetDefaultAudioEndpoint(flow, Role.Multimedia);
        return device.ID;
    }

    internal void SetApp(string id, float? volume, bool? mute)
    {
        bool changed = false;
        VisitSessions(Endpoints(DataFlow.Render), (session, key, _) =>
        {
            if (!string.Equals(key, id, StringComparison.OrdinalIgnoreCase))
                return;
            var control = session.SimpleAudioVolume;
            if (volume is { } level)
                control.Volume = Math.Clamp(level, 0, 1);
            if (mute is { } muted)
                control.Mute = muted;
            changed = true;
        });
        if (!changed)
            throw new InvalidOperationException("No available audio session accepted the change.");
    }

    internal void SetEndpoint(string id, float? volume = null, bool? mute = null)
    {
        using var device = devices.GetDevice(id);
        var control = device.AudioEndpointVolume;
        if (volume is { } level)
            control.MasterVolumeLevelScalar = Math.Clamp(level, 0, 1);
        if (mute is { } state)
            control.Mute = state;
    }

    internal void Switch(string id, DataFlow flow)
    {
        if (!Endpoints(flow).Any(device => SameEndpoint(device.Id, id)))
            throw new InvalidOperationException("This audio device is no longer available.");
        AudioEndpointPolicy.Set(id, Role.Multimedia);
    }

    internal AppRoute ReadAppOutput(string id)
    {
        var processes = AppProcesses(id, Endpoints(DataFlow.Render));
        using var routes = new AppAudioRouting();
        var choices = processes.SelectMany(pid => new[] { routes.Get(pid, Role.Console), routes.Get(pid, Role.Multimedia) })
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return choices.Length == 1 ? new(choices[0], false) : new(null, true);
    }

    internal void SetAppOutput(string id, string? endpoint)
    {
        var outputs = Endpoints(DataFlow.Render);
        if (endpoint is not null && !outputs.Any(output => SameEndpoint(output.Id, endpoint)))
            throw new InvalidOperationException("This audio device is no longer available.");
        var processes = AppProcesses(id, outputs);
        using var routes = new AppAudioRouting();
        routes.Set(processes, endpoint);
    }

    private uint[] AppProcesses(string id, AudioEndpoint[] outputs)
    {
        if (id == "system-sounds")
            throw new InvalidOperationException("System Sounds use the Windows output setting.");
        var processes = new HashSet<uint>();
        VisitSessions(outputs, (session, key, _) =>
        {
            if (string.Equals(key, id, StringComparison.OrdinalIgnoreCase) && session.GetProcessID is > 0 and var pid)
                processes.Add(pid);
        });
        return processes.Count > 0 ? processes.ToArray() : throw new InvalidOperationException("Play audio in this app and try again.");
    }

    internal void ToggleMicrophones()
    {
        if (mutedByDako.Count > 0)
        {
            RestoreMicrophones();
            return;
        }

        var inputs = Endpoints(DataFlow.Capture);
        if (inputs.Length > 0 && inputs.All(input => input.Muted))
        {
            foreach (var input in inputs)
                SetEndpoint(input.Id, mute: false);
            return;
        }

        foreach (var input in inputs.Where(input => !input.Muted))
        {
            SetEndpoint(input.Id, mute: true);
            mutedByDako[input.Id] = input.Muted;
        }
    }

    private void RestoreMicrophones()
    {
        foreach (var (id, state) in mutedByDako.ToArray())
        {
            try
            {
                SetEndpoint(id, mute: state);
                mutedByDako.Remove(id);
            }
            catch (System.Runtime.InteropServices.COMException error)
            {
                SettingsStore.Log(error);
            }
        }
    }

    private void VisitSessions(AudioEndpoint[] endpoints, Action<AudioSessionControl, string, string> action)
    {
        var paths = new Dictionary<uint, string?>();
        foreach (var endpoint in endpoints)
        {
            try
            {
                using var device = devices.GetDevice(endpoint.Id);
                var sessions = device.AudioSessionManager.Sessions;
                for (var index = 0; index < sessions.Count; index++)
                {
                    try
                    {
                        using var session = sessions[index];
                        if (session.State == AudioSessionState.AudioSessionStateExpired)
                            continue;
                        var pid = session.GetProcessID;
                        if (session.IsSystemSoundsSession)
                        {
                            action(session, "system-sounds", "System Sounds");
                            continue;
                        }
                        if (!paths.TryGetValue(pid, out var executable))
                            paths[pid] = executable = WindowAppInfo.Executable(pid);
                        var name = System.IO.Path.GetFileNameWithoutExtension(executable);
                        if (string.IsNullOrWhiteSpace(name))
                            name = string.IsNullOrWhiteSpace(session.DisplayName) ? $"App {pid}" : session.DisplayName;
                        action(session, executable ?? session.GetSessionIdentifier, name);
                    }
                    catch (System.Runtime.InteropServices.COMException) { }
                }
            }
            catch (System.Runtime.InteropServices.COMException) { }
        }
    }

    internal AudioPeakRoster OpenPeaks(AudioEndpoint[] endpoints, string? defaultOutput)
    {
        var roster = new AudioPeakRoster();
        try
        {
            if (defaultOutput is not null)
            {
                using var device = devices.GetDevice(defaultOutput);
                roster.AddMaster(device.AudioMeterInformation);
            }
        }
        catch (System.Runtime.InteropServices.COMException) { }
        VisitSessions(endpoints, (session, app, _) => roster.Add(app, session.AudioMeterInformation));
        return roster;
    }

    internal sealed class AudioPeakRoster
    {
        private readonly Dictionary<string, List<AudioMeterInformation>> meters = new(StringComparer.OrdinalIgnoreCase);

        internal void AddMaster(AudioMeterInformation meter) => Add("", meter);

        internal void Add(string key, AudioMeterInformation meter)
        {
            if (!meters.TryGetValue(key, out var list)) meters.Add(key, list = []);
            list.Add(meter);
        }

        internal float Read(string key)
        {
            if (!meters.TryGetValue(key, out var list)) return 0;
            float highest = 0;
            foreach (var meter in list)
            {
                try { highest = Math.Max(highest, meter.MasterPeakValue); }
                catch (System.Runtime.InteropServices.COMException) { }
            }
            return highest;
        }
    }

    internal static bool SameEndpoint(string? first, string? second) =>
        StringComparer.OrdinalIgnoreCase.Equals(first, second);

    public void Dispose()
    {
        RestoreMicrophones();
        devices.Dispose();
    }
}
