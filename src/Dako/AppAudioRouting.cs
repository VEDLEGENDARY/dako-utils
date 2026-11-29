using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Dako;

internal sealed unsafe class AppAudioRouting : IDisposable
{
    private const string Prefix = @"\\?\SWD#MMDEVAPI#";
    private const string Suffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    private IntPtr factory;

    internal AppAudioRouting()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19044))
            throw new PlatformNotSupportedException("Use the Windows volume mixer for per-app output.");

        const string className = "Windows.Media.Internal.AudioPolicyConfig";
        var id = new Guid("ab3d4648-e242-459f-b02f-541c70306324");
        var name = CreateString(className);
        try
        {
            var result = RoGetActivationFactory(name, ref id, out factory);
            if (result < 0 || factory == IntPtr.Zero)
                throw new PlatformNotSupportedException("Direct per-app output is unavailable. Use the Windows volume mixer.");
        }
        finally { WindowsDeleteString(name); }
    }

    internal string? Get(uint pid, Role role)
    {
        var table = *(IntPtr**)factory;
        // This private IInspectable interface places Set/Get after 19 context methods.
        var get = (delegate* unmanaged[Stdcall]<IntPtr, uint, DataFlow, Role, IntPtr*, int>)table[26];
        IntPtr value = IntPtr.Zero;
        var result = get(factory, pid, DataFlow.Render, role, &value);
        try
        {
            if (result is unchecked((int)0x80070490) or unchecked((int)0x80070002))
                return null;
            Marshal.ThrowExceptionForHR(result);
            if (value == IntPtr.Zero)
                return null;
            var buffer = WindowsGetStringRawBuffer(value, out var length);
            var id = Marshal.PtrToStringUni(buffer, checked((int)length));
            return id is not null && id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
                && id.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase) ? id[Prefix.Length..^Suffix.Length] :
                string.IsNullOrWhiteSpace(id) ? null : id;
        }
        finally
        {
            if (value != IntPtr.Zero)
                WindowsDeleteString(value);
        }
    }

    internal void Set(IReadOnlyList<uint> processes, string? endpoint)
    {
        var prior = new List<(uint Process, Role Role, string? Endpoint)>();
        foreach (var pid in processes)
        {
            prior.Add((pid, Role.Console, Get(pid, Role.Console)));
            prior.Add((pid, Role.Multimedia, Get(pid, Role.Multimedia)));
        }

        var index = 0;
        try
        {
            for (; index < prior.Count; index++)
            {
                var route = prior[index];
                Write(route.Process, route.Role, endpoint);
            }
        }
        catch
        {
            while (--index >= 0)
            {
                var route = prior[index];
                try { Write(route.Process, route.Role, route.Endpoint); }
                catch (Exception error) { SettingsStore.Log(error); }
            }
            throw;
        }
    }

    private void Write(uint pid, Role role, string? endpoint)
    {
        var table = *(IntPtr**)factory;
        var set = (delegate* unmanaged[Stdcall]<IntPtr, uint, DataFlow, Role, IntPtr, int>)table[25];
        var value = endpoint is null ? IntPtr.Zero : CreateString(Prefix + endpoint + Suffix);
        try { Marshal.ThrowExceptionForHR(set(factory, pid, DataFlow.Render, role, value)); }
        finally
        {
            if (value != IntPtr.Zero)
                WindowsDeleteString(value);
        }
    }

    private static IntPtr CreateString(string content)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(content, (uint)content.Length, out var value));
        return value;
    }

    public void Dispose()
    {
        if (factory == IntPtr.Zero)
            return;
        Marshal.Release(factory);
        factory = IntPtr.Zero;
    }

    [DllImport("combase.dll", ExactSpelling = true)] private static extern int RoGetActivationFactory(IntPtr name, ref Guid id, out IntPtr factory);
    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, uint length, out IntPtr value);
    [DllImport("combase.dll", ExactSpelling = true)] private static extern int WindowsDeleteString(IntPtr value);
    [DllImport("combase.dll", ExactSpelling = true)] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr value, out uint length);
}
