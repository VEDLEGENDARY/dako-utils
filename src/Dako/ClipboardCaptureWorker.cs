using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Dako;

internal sealed class ClipboardCaptureWorker : IDisposable
{
    private readonly TaskCompletionSource<Dispatcher> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread thread;

    internal ClipboardCaptureWorker()
    {
        thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Dako Clipboard" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    internal async Task<ClipboardItem?> ReadAsync(bool cleanLinks)
    {
        var dispatcher = await ready.Task.ConfigureAwait(false);
        return await dispatcher.InvokeAsync(() =>
        {
            var item = ClipboardVault.Capture();
            if (cleanLinks && item is { Kind: ClipKind.Text, Text: { } text })
                item = item with { Text = CleanUrl.Clean(text) };
            return item?.WithHash();
        }).Task.ConfigureAwait(false);
    }

    public void Dispose()
    {
        ready.Task.GetAwaiter().GetResult().BeginInvokeShutdown(DispatcherPriority.Send);
        thread.Join();
    }
}
