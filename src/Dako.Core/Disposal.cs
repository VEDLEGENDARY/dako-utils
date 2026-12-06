namespace Dako;

internal static class Disposal
{
    internal static void Clear<T>(ref T? resource) where T : class, IDisposable
    {
        resource?.Dispose();
        resource = null;
    }
}
