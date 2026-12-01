using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Dako;

internal sealed class UiScheduler : IDisposable
{
    private readonly Scheduler scheduler = new(reportError: SettingsStore.Log);
    internal static UiScheduler Current { get; private set; } = null!;

    internal UiScheduler() => Current = this;

    internal IDisposable At(Dispatcher dispatcher, DateTimeOffset due, Action action)
    {
        var token = new UiCall(action);
        token.Job = scheduler.At(due, () => dispatcher.InvokeAsync(token.Invoke, DispatcherPriority.Background));
        return token;
    }

    internal IDisposable Every(Dispatcher dispatcher, TimeSpan period, Action action) =>
        scheduler.Every(period, period * .15, async token =>
        {
            await dispatcher.InvokeAsync(action, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
        });

    internal IDisposable EveryAsync(Dispatcher dispatcher, TimeSpan period, Func<Task> action) =>
        scheduler.Every(period, period * .15, async token =>
        {
            var task = await dispatcher.InvokeAsync(action, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
            await task.ConfigureAwait(false);
        });

    public void Dispose() => scheduler.Dispose();

    private sealed class UiCall(Action action) : IDisposable
    {
        private bool cancelled;
        internal IDisposable? Job { get; set; }
        internal void Invoke()
        {
            if (!cancelled)
                action();
        }
        public void Dispose()
        {
            cancelled = true;
            Job?.Dispose();
            Job = null;
        }
    }
}
