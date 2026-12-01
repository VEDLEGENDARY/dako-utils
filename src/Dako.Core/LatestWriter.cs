using System.Threading.Channels;

namespace Dako;

// One worker owns the files. The pending slot is replaced by a newer complete snapshot.
internal sealed class LatestWriter<T> : IDisposable
{
    private readonly Channel<T> pending = Channel.CreateBounded<T>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropOldest
    });
    private readonly Task worker;

    internal LatestWriter(TimeSpan debounce, Action<T> write, Action<Exception> reportError) =>
        worker = Task.Run(async () =>
        {
            while (await pending.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                var value = await pending.Reader.ReadAsync().ConfigureAwait(false);
                await Task.Delay(debounce).ConfigureAwait(false);
                Drain(ref value);
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        write(value);
                        break;
                    }
                    catch (Exception error) when (attempt < 2 && error is IOException or UnauthorizedAccessException)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(150 << attempt)).ConfigureAwait(false);
                        Drain(ref value);
                    }
                    catch (Exception error)
                    {
                        reportError(error);
                        break;
                    }
                }
            }
        });

    private void Drain(ref T value)
    {
        while (pending.Reader.TryRead(out var latest))
            value = latest;
    }

    internal void Queue(T value)
    {
        if (!pending.Writer.TryWrite(value))
            throw new ObjectDisposedException(nameof(LatestWriter<T>));
    }

    public void Dispose()
    {
        pending.Writer.TryComplete();
        worker.GetAwaiter().GetResult();
    }
}
