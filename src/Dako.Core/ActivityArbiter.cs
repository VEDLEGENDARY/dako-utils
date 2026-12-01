namespace Dako;

[Flags]
internal enum IslandCompactActivity { None = 0, Timer = 1, Downloads = 2, Music = 4, Calendar = 8, KeepAwake = 16, Agents = 32 }

internal static class ActivityArbiter
{
    internal const IslandCompactActivity All = IslandCompactActivity.Timer | IslandCompactActivity.Downloads |
        IslandCompactActivity.Music | IslandCompactActivity.Calendar | IslandCompactActivity.KeepAwake | IslandCompactActivity.Agents;
    private static readonly IslandCompactActivity[] Order = [IslandCompactActivity.Timer, IslandCompactActivity.Downloads,
        IslandCompactActivity.Agents, IslandCompactActivity.Calendar, IslandCompactActivity.Music, IslandCompactActivity.KeepAwake];
    internal static (IslandCompactActivity Primary, IslandCompactActivity Companion) Resolve(
        IslandCompactActivity available, IslandCompactActivity preferred, IslandCompactActivity companion, bool running)
    {
        var selected = (available & preferred) != 0 ? preferred : First(available);
        return (selected, selected == preferred ? Companions(selected, available, running) & companion : IslandCompactActivity.None);
    }

    internal static IslandCompactActivity First(IslandCompactActivity available) =>
        Order.FirstOrDefault(activity => (available & activity) != 0);

    internal static IEnumerable<IslandCompactActivity> Choices(IslandCompactActivity available) =>
        Order.Where(activity => (available & activity) != 0);

    internal static int Count(IslandCompactActivity available) =>
        System.Numerics.BitOperations.PopCount((uint)available);

    internal static IslandCompactActivity Companions(IslandCompactActivity primary, IslandCompactActivity available, bool running)
    {
        if ((available & primary) == 0)
            return IslandCompactActivity.None;
        return available & (primary switch
        {
            IslandCompactActivity.Timer => IslandCompactActivity.Downloads |
                (running ? IslandCompactActivity.Music | IslandCompactActivity.Calendar | IslandCompactActivity.Agents : IslandCompactActivity.None),
            IslandCompactActivity.Calendar => IslandCompactActivity.Downloads | IslandCompactActivity.Music | IslandCompactActivity.Agents,
            _ => IslandCompactActivity.None
        });
    }

}
