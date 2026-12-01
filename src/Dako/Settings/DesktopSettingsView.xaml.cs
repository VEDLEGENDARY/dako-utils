using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Dako.MenuBar;
using Dako.Menus;
using static Dako.ShellStrings;

namespace Dako;

internal partial class DesktopSettingsView : UserControl
{
    private readonly Action openIsland;

    internal DesktopSettingsView(DesktopSettingsModel model, Action openIsland)
    {
        this.openIsland = openIsland;
        InitializeComponent();
        DataContext = model;
        ClockPicker.SetMenu(() => Enum.GetValues<MenuBarClock>().Select(clock => new MenuEntry(
            Text(DesktopSettingsModel.ClockKey(clock)), MenuKind.Radio, Checked: model.Clock == clock,
            Invoke: () => model.SetClock(clock))).ToArray());
        AccentPicker.SetMenu(() => new[] { false, true }.Select(blue => new MenuEntry(
            Text(blue ? "AccentBlue" : "AccentWindows"), MenuKind.Radio, Checked: model.UseBlueAccent == blue,
            Invoke: () => model.SetAccent(blue))).ToArray());
    }

    private void OpenIsland(object sender, RoutedEventArgs args) => openIsland();
}
