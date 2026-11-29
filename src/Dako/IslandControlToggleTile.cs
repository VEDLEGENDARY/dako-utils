using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako;

internal class IslandControlToggleTile : Button
{
    internal bool Active { get; private set; }
    private IslandColorTransition? fill;
    private (bool Active, string? Symbol, Color? Accent, bool WhiteInk)? appearance;

    internal void Refresh(bool active, string? symbol = null, Color? accent = null, bool whiteInk = false)
    {
        if (appearance == (active, symbol, accent, whiteInk)) return;
        bool previous = Active;
        Active = active;
        appearance = (active, symbol, accent, whiteInk);
        if (Content is StackPanel { Children.Count: > 0 } content && content.Children[0] is Border circle &&
            circle.Child is Image { Source: DrawingImage original } image)
        {
            var to = active ? accent ?? Color.FromRgb(255, 214, 10) : Color.FromArgb(19, 255, 255, 255);
            fill ??= new IslandColorTransition(this, (circle.Background as SolidColorBrush)?.Color ?? Colors.Transparent);
            circle.Background = fill.Brush;
            fill.Retarget(to);
            var ink = active ? whiteInk ? Brushes.White : Brushes.Black : new SolidColorBrush(Color.FromArgb(217, 255, 255, 255));
            if (symbol is not null) image.Source = IslandControlTile.Icon(symbol, ink).Source;
            else
            {
                var drawing = original.Drawing.Clone();
                Recolor(drawing, ink, active);
                drawing.Freeze();
                image.Source = new DrawingImage(drawing);
            }
        }
        if (previous != active && UIElementAutomationPeer.FromElement(this) is { } peer)
            peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty,
                active ? ToggleState.Off : ToggleState.On, active ? ToggleState.On : ToggleState.Off);
    }

    private static void Recolor(Drawing drawing, Brush ink, bool active)
    {
        if (drawing is DrawingGroup group)
            foreach (var child in group.Children) Recolor(child, ink, active);
        else if (drawing is GeometryDrawing { Pen: { } pen } geometry)
        {
            geometry.Pen = pen.Clone();
            geometry.Pen.Brush = ink;
            // The active cup is filled, as in the source's cup.and.saucer.fill.
            if (geometry.Geometry.Bounds.Height > 3) geometry.Brush = active ? ink : null;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TogglePeer(this);
    private sealed class TogglePeer(IslandControlToggleTile owner) : ButtonAutomationPeer(owner), IToggleProvider
    {
        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Toggle
            ? this : base.GetPattern(patternInterface);
        public ToggleState ToggleState => owner.Active ? ToggleState.On : ToggleState.Off;
        public void Toggle()
        {
            if (!owner.IsEnabled) throw new ElementNotEnabledException();
            owner.OnClick();
        }
    }
}
