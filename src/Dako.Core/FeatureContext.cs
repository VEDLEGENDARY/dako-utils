namespace Dako;

internal sealed class FeatureContext : IDisposable
{
    private readonly CancellationTokenSource cancellation = new();
    private readonly List<IDisposable> resources = [];
    private bool disposed;

    internal CancellationToken Token => cancellation.Token;

    internal T Own<T>(T resource) where T : IDisposable
    {
        if (disposed)
        {
            resource.Dispose();
            throw new ObjectDisposedException(nameof(FeatureContext));
        }
        resources.Add(resource);
        return resource;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        List<Exception> failures = [];
        try { cancellation.Cancel(); }
        catch (Exception error) { failures.Add(error); }
        for (var index = resources.Count - 1; index >= 0; index--)
        {
            try { resources[index].Dispose(); }
            catch (Exception error) { failures.Add(error); }
        }
        resources.Clear();
        cancellation.Dispose();
        if (failures.Count > 0)
            throw new AggregateException(failures);
    }
}
