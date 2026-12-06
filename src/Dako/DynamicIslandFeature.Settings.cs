using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dako.NotificationCenter;
using static Dako.ShellStrings;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed partial class DynamicIslandFeature
{
    public void SettingsChanged()
    {
        SyncDownloadsFolder();
        RefreshCalendarCountdown();
        if (calendarTile is { } calendarShortcut) _ = calendarShortcut.RefreshAsync();
        RefreshLiveAgents();
        WatchKeepAwake(AvailableKeepAwake);
        if (mountedPage is IslandAgentsPage agents)
            agents.Refresh();
        if (!readSettings().IslandLyricsEnabled)
            lyricsWindow?.Close();
        UpdateLyricsButton();
        timerPage?.Render();
        if (expanded && !showingSections && activeSection == IslandSection.Controls && embeddedFeature is null && ControlsToolsChanged)
            ShowSection(IslandSection.Controls);
        if (!showingSections && activeSection == IslandSection.Downloads)
            RenderDownloads();
        Reposition();
        RenderActivity();
        ScheduleHover();
        if (capsule is { } island)
            island.ShapeAttached = readSettings().IslandAttachedNotch;
        RefreshMascot();
        if (showingSections && (page?.Content is not IslandSectionGallery gallery ||
            gallery.Compact != readSettings().IslandCompact))
            ShowSections();
        if (details is not null)
            details.Width = OpenWidth - 2 * HorizontalInset;
        if (sectionSearch is not null)
            sectionSearch.AvailableWidth = Math.Max(1, HeaderLeadingRoom - 34);
        UpdateCalendarHeading();
        UpdateControlsBand();
        if (brightnessBand?.Content is IslandBrightnessControls brightnessControls)
            brightnessControls.SyncRefresh();
        if (pageScroller is not null)
            pageScroller.MaxHeight = PageViewportHeight;
        UpdateCalendarSurface();
        if (leftRail is not null)
            leftRail.Margin = RailMargin(HorizontalAlignment.Left);
        if (rightRail is not null)
            rightRail.Margin = RailMargin(HorizontalAlignment.Right);
        ResizeSection();
        if (selectedEmbeddedFeature is { } destination && !EmbeddedDestinationAvailable(destination))
        {
            selectedEmbeddedFeature = null;
            ShowSections();
        }
        else if (!showingSections && activeSection == IslandSection.Calendar && embeddedFeature is null &&
            !string.Equals(calendarPage?.FilePath, readSettings().IslandCalendarFile, StringComparison.Ordinal))
            ShowSection(IslandSection.Calendar);
        else if (!showingSections && activeSection == IslandSection.Controls && embeddedFeature is null &&
            ControlsToolsChanged)
            ShowSection(IslandSection.Controls);
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var block = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            block.Children.Add(new TextBlock { Text = Text("SettingsIsland"), Foreground = Dako.ThemeInk.Island, FontWeight = FontWeights.SemiBold });
            block.Children.Add(SettingsSchema.Rows(SettingsSchema.Action(Text("IslandFocus"), OpenFromKeyboard,
                shortcut: hotkeys.Describe(OpenShortcut))));
            var displayLabel = new TextBlock { Text = Text("IslandDisplay"), Foreground = Dako.ThemeInk.Island, Margin = new Thickness(0, 5, 0, 4) };
            block.Children.Add(displayLabel);
            var displays = new ComboBox();
            AutomationProperties.SetLabeledBy(displays, displayLabel);
            var primary = new ComboBoxItem { Content = Text("IslandPrimaryDisplay") };
            displays.Items.Add(primary);
            var preferred = readSettings().IslandDisplay;
            ComboBoxItem? selectedDisplay = null;
            foreach (var screen in Forms.Screen.AllScreens)
            {
                var choice = new ComboBoxItem { Content = screen.DeviceName, Tag = screen.DeviceName };
                displays.Items.Add(choice);
                if (string.Equals(preferred, screen.DeviceName, StringComparison.OrdinalIgnoreCase))
                    selectedDisplay = choice;
            }
            if (!string.IsNullOrWhiteSpace(preferred) && selectedDisplay is null)
            {
                selectedDisplay = new ComboBoxItem
                {
                    Content = string.Format(Text("IslandDisplayDisconnected"), preferred),
                    IsEnabled = false
                };
                displays.Items.Add(selectedDisplay);
            }
            displays.SelectedItem = selectedDisplay ?? primary;
            displays.SelectionChanged += (_, _) =>
            {
                if (displays.SelectedItem is ComboBoxItem { IsEnabled: true } choice)
                    save(readSettings() with { IslandDisplay = choice.Tag as string });
            };
            block.Children.Add(displays);
            var current = readSettings();
            block.Children.Add(SettingsSchema.IslandPreview());
            block.Children.Add(SettingsSchema.Rows(
                SettingsSchema.Toggle(Text("IslandCompactSetting"), current.IslandCompact,
                    value => save(readSettings() with { IslandCompact = value })),
                SettingsSchema.Toggle(Text("IslandTopBarSetting"), current.IslandTopBar,
                    value => save(readSettings() with { IslandTopBar = value }))));
            block.Children.Add(IslandControls.Settings(readSettings, save, ControlAvailable, SetupControl));
            block.Children.Add(SettingsSchema.Rows(
                SettingsSchema.Toggle(Text("IslandCodexSetting"), current.IslandShowCodexActivity,
                    value => save(readSettings() with { IslandShowCodexActivity = value })),
                SettingsSchema.Toggle(Text("IslandShowLiveAgents"), current.IslandShowLiveAgents,
                    value => save(readSettings() with { IslandShowLiveAgents = value })),
                SettingsSchema.Toggle(Text("IslandClaudeActivity"), current.IslandShowClaudeActivity,
                    value => save(readSettings() with { IslandShowClaudeActivity = value })),
                SettingsSchema.Toggle(Text("IslandCopilotActivity"), current.IslandShowCopilotActivity,
                    value => save(readSettings() with { IslandShowCopilotActivity = value })),
                SettingsSchema.Toggle(Text("IslandOpenCodeActivity"), current.IslandShowOpenCodeActivity,
                    value => save(readSettings() with { IslandShowOpenCodeActivity = value })),
                SettingsSchema.Toggle(Text("IslandShowKeepAwakeActivity"), current.IslandShowKeepAwakeActivity,
                    value => save(readSettings() with { IslandShowKeepAwakeActivity = value })),
                SettingsSchema.Toggle(Text("IslandSpectrumSetting"), current.IslandLiveSpectrum,
                    value => save(readSettings() with { IslandLiveSpectrum = value })),
                SettingsSchema.Toggle(Text("LyricsSetting"), current.IslandLyricsEnabled,
                    value => save(readSettings() with { IslandLyricsEnabled = value })),
                SettingsSchema.Toggle(Text("IslandMascotSetting"), current.IslandShowMascot,
                    value => save(readSettings() with { IslandShowMascot = value })),
                SettingsSchema.Toggle(Text("IslandCalendarShowCountdown"), current.IslandCalendarCountdown,
                    value => save(readSettings() with { IslandCalendarCountdown = value })),
                SettingsSchema.Toggle(Text("IslandCalendarShowTimeLeft"), current.IslandCalendarTimeLeft,
                    value => save(readSettings() with { IslandCalendarTimeLeft = value }))));
            AddNumberChoice(Text("IslandCalendarCountdownLead"), [15, 30, 60, 120], current.IslandCalendarLeadMinutes,
                value => save(readSettings() with { IslandCalendarLeadMinutes = value }),
                value => string.Format(Text("IslandTimerMinutes"), value));
            AddNumberChoice(Text("IslandHoverDelay"), [100, 250, 500, 750, 1000], current.IslandHoverMilliseconds,
                value => save(readSettings() with { IslandHoverMilliseconds = value }));
            AddNumberChoice(Text("IslandCloseDelay"), [100, 180, 300, 500, 1000, 2000], current.IslandCloseMilliseconds,
                value => save(readSettings() with { IslandCloseMilliseconds = value }));
            return block;

            void AddNumberChoice(string label, int[] presets, int selected, Action<int> change, Func<int, string>? format = null)
            {
                block.Children.Add(Label(label, 12));
                var values = presets.Append(selected).Distinct().Order().ToArray();
                var choice = SettingsSchema.Rows(SettingsSchema.Choice(label, values, selected,
                    value => format?.Invoke(value) ?? $"{value} ms", change));
                choice.Margin = new Thickness(0, 2, 0, 6);
                block.Children.Add(choice);
            }
        }
    }
}
