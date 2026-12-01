using System;
using System.Linq;
using System.Threading.Tasks;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandAgentsPage : IslandFeedPage
{
    private readonly Func<AppSettings> read;
    private IDisposable? refresh;

    internal IslandAgentsPage(Func<AppSettings> read)
    {
        this.read = read;
        Present(new("IslandAgentsChecking", [], "IslandCalendarRefresh", Refresh));
    }

    protected override IslandFeedContent Error => new("IslandAgentsError", [], "IslandCalendarRefresh", Refresh);

    protected override void OnActivated() =>
        refresh = UiScheduler.Current.EveryAsync(View.Dispatcher, TimeSpan.FromSeconds(5), () => RequestRefresh());

    protected override void OnDeactivated()
    {
        refresh?.Dispose();
        refresh = null;
    }

    internal void Refresh() => _ = RequestRefresh();

    protected override async Task<IslandFeedContent> ReadAsync(bool requestAccess)
    {
        var settings = read();
        var items = await IslandAgents.ReadAsync(settings.IslandShowCodexActivity, settings.IslandShowClaudeActivity,
            settings.IslandShowCopilotActivity, settings.IslandShowOpenCodeActivity);
        var rows = items.Select(item => new IslandFeedRow(
            item.Running ? string.Format(Text("IslandAgentRunning"), item.Name) : item.Name,
            item.LastSessionUpdate is { } last ? string.Format(Text("IslandAgentUpdated"), last.ToLocalTime()) : null)).ToArray();

        var noActivity = settings.IslandShowCodexActivity || settings.IslandShowClaudeActivity ||
            settings.IslandShowCopilotActivity || settings.IslandShowOpenCodeActivity;
        return new(noActivity ? "IslandAgentsNoActivity" : "IslandAgentsEmpty", rows, "IslandCalendarRefresh", Refresh);
    }
}
