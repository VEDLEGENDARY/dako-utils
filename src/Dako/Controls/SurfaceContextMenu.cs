using System.Windows.Controls;

namespace Dako;

internal sealed class SurfaceContextMenu : ContextMenu
{
    internal SurfaceContextMenu() => Style = OverlayHost.ShellStyle("Surface.ContextMenu");
}
