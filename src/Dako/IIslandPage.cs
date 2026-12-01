using System.Windows;

namespace Dako;

internal interface IIslandPage
{
    FrameworkElement View { get; }
    void Activate();
    void Deactivate();
}
