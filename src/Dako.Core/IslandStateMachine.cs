namespace Dako;

internal enum IslandState { Hidden, Collapsed, Peeking, Expanded, Pinned }
internal enum IslandTransition { None, Expand, Collapse }

internal sealed class IslandStateMachine
{
    internal bool Suppressed { get; set; } = true;
    internal bool Expanded { get; set; }
    internal bool Pinned { get; set; }
    private bool pointerInside;
    private bool awaitReentry;
    internal bool PointerInside
    {
        get => pointerInside;
        set
        {
            pointerInside = value;
            if (!value) awaitReentry = false;
        }
    }

    internal void WaitForPointerReentry() => awaitReentry = pointerInside;

    internal IslandState State => Suppressed ? IslandState.Hidden
        : Expanded ? Pinned ? IslandState.Pinned : IslandState.Expanded
        : PointerInside ? IslandState.Peeking : IslandState.Collapsed;

    internal IslandTransition HoverTransition(bool interactionBlocksOpening, bool interactionBlocksClosing) =>
        State switch
        {
            IslandState.Peeking when !interactionBlocksOpening && !awaitReentry => IslandTransition.Expand,
            IslandState.Expanded when !PointerInside && !interactionBlocksClosing => IslandTransition.Collapse,
            _ => IslandTransition.None
        };
}
