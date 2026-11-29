using System;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Dako;

internal static class AudioEndpointPolicy
{
    private static readonly Guid PolicyClass = new("870af99c-171d-4f9e-af0d-e63df40c2bc9");

    internal static void Set(string endpoint, Role role)
    {
        var type = Type.GetTypeFromCLSID(PolicyClass, throwOnError: true)!;
        var policy = Activator.CreateInstance(type)!;
        try { Marshal.ThrowExceptionForHR(((IPolicyConfig)policy).SetDefaultEndpoint(endpoint, role)); }
        finally { Marshal.ReleaseComObject(policy); }
    }

    // Undocumented Windows endpoint policy; placeholders preserve the preceding COM vtable slots.
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string endpoint, Role role);
    }
}
