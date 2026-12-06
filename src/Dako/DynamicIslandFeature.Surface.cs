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
    private Grid BuildSurface()
    {
        var surface = new Grid();
        surface.Children.Add(BuildPill());
        leftRail = Rail(HorizontalAlignment.Left);
        rightRail = Rail(HorizontalAlignment.Right);
        AddRailButton(leftRail, "☷", Text("IslandSections"), () => ShowSections());
        AddRailButton(leftRail, "◷", SectionTitle(IslandSection.Timer), () => ShowSection(IslandSection.Timer));
        AddRailButton(rightRail, "⚙", Text("Settings"), showSettings);
        AddRailButton(rightRail, "♫", SectionTitle(IslandSection.Music), () => ShowSection(IslandSection.Music));
        surface.Children.Add(leftRail);
        surface.Children.Add(rightRail);
        RefreshMascot();
        foreach (var target in new FrameworkElement[] { capsule!, leftRail, rightRail })
        {
            target.MouseEnter += (_, _) => QueuePointer();
            target.MouseLeave += (_, _) => QueuePointer();
            target.PreviewMouseLeftButtonUp += (_, _) => QueuePointer();
            target.LostMouseCapture += (_, _) => QueuePointer();
            target.LostTouchCapture += (_, _) => QueuePointer();
        }
        return surface;
    }

    internal Rect? SummonOrigin()
    {
        if (capsule is not { IsVisible: true } body || PresentationSource.FromVisual(body) is null) return null;
        var size = body.Drawn;
        double left = (body.ActualWidth - size.Width) / 2;
        return new Rect(body.PointToScreen(new Point(left, 0)), body.PointToScreen(new Point(left + size.Width, size.Height)));
    }

    internal void CommandOpened() => mascot?.React(Dako.Core.MascotCue.Surprise);

    private void RefreshMascot()
    {
        if (rightRail is null || capsule is null) return;
        bool show = readSettings().IslandShowMascot;
        capsule.AllowDrop = show;
        if (show && mascot is null)
        {
            mascot = new IslandMascot();
            rightRail.Children.Add(mascot);
        }
        else if (!show && mascot is not null)
        {
            rightRail.Children.Remove(mascot);
            mascot = null;
        }
    }

    private StackPanel Rail(HorizontalAlignment side) => new()
    {
        HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Top,
        Margin = RailMargin(side), Visibility = Visibility.Collapsed
    };

    private Thickness RailMargin(HorizontalAlignment side)
    {
        const double gutter = 5;
        return new Thickness(side == HorizontalAlignment.Left ? gutter : 5, 42,
            side == HorizontalAlignment.Right ? gutter : 5, 0);
    }

    private static void AddRailButton(StackPanel rail, string glyph, string label, Action? action)
    {
        if (action is null)
            return;
        var button = Chip(glyph, action);
        button.Style = OverlayHost.ShellStyle("IslandRailButton");
        button.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        rail.Children.Add(button);
    }

    private IslandBody BuildPill()
    {
        double height = readSettings().IslandAttachedNotch ? CollapsedHeight : IdleCapsuleHeight;
        capsule = new IslandBody(new Size(CollapsedWidth, height), readSettings().IslandAttachedNotch, CapsuleMargin);
        capsule.SetResourceReference(Panel.BackgroundProperty, "Island.Body");
        capsule.PreviewMouseMove += (_, e) => mascot?.Look(e);
        capsule.MouseLeave += (_, _) => mascot?.React(Dako.Core.MascotCue.Leave);
        capsule.PreviewDragEnter += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) mascot?.React(Dako.Core.MascotCue.Surprise);
        };
        AutomationProperties.SetName(capsule, "Dynamic Island");
        var body = new StackPanel();
        strip = new TextBlock
        {
            Foreground = Dako.ThemeInk.Island, FontSize = 12, FontWeight = FontWeights.SemiBold, MinHeight = 15,
            Background = Brushes.Transparent,
            TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(12, 7, 12, 5), Cursor = Cursors.Hand, ToolTip = Text("IslandPinHint"),
            IsManipulationEnabled = true
        };
        strip.MouseLeftButtonUp += (_, args) =>
        {
            if (args.StylusDevice?.TabletDevice.Type != TabletDeviceType.Touch)
                TogglePin();
        };
        strip.ManipulationStarting += (_, args) =>
        {
            args.Mode = ManipulationModes.Translate;
            args.ManipulationContainer = capsule;
        };
        strip.ManipulationCompleted += (_, args) =>
        {
            if (!expanded || suppressed)
                return;
            ScheduleHover();
            CompleteStripGesture(args.TotalManipulation.Translation);
        };
        AutomationProperties.SetLiveSetting(strip, AutomationLiveSetting.Polite);
        if (shelf is not null)
        {
            var header = strip;
            var dropHighlight = Dako.ThemeInk.Brush("Island.DropSurface");
            dropHighlight.Freeze();
            ShelfFeature.BindDropTarget(header, shelf, active =>
                header.Background = active ? dropHighlight : Brushes.Transparent);
        }
        body.Children.Add(strip);
        body.Children.Add(BuildDownloadActivity());
        recordingPresence = new RecordingPresence(() => { if (recordingSource is { } source) _ = source.ToggleRecordingAsync(); })
            { Visibility = Visibility.Collapsed, MinHeight = CollapsedHeight };
        body.Children.Add(recordingPresence);
        levelHud = new LevelHudView { Visibility = Visibility.Collapsed, MinHeight = CollapsedHeight };
        body.Children.Add(levelHud);
        compactTimer = new IslandCompactTimer(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            DownloadStatusIcon(true, filled: true), () => OpenCompactActivity(IslandSection.Timer), OpenCompactCompanion);
        body.Children.Add(compactTimer);
        compactMusic = new IslandCompactMusic(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            () => OpenCompactActivity(IslandSection.Music), ToggleCompactMusic, SkipCompactTrack);
        body.Children.Add(compactMusic);
        compactCalendar = new IslandCompactCalendar(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            DownloadStatusIcon(true, filled: true), OpenCalendarCountdown, OpenCompactCompanion);
        body.Children.Add(compactCalendar);
        compactAwake = new IslandCompactAwake(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            () => OpenCompactActivity(IslandSection.Controls));
        body.Children.Add(compactAwake);
        compactAgent = new IslandCompactAgent(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            () => OpenCompactActivity(IslandSection.Agents));
        body.Children.Add(compactAgent);
        activityPickerHeaderSpace = new Border { Height = CollapsedHeight, Visibility = Visibility.Collapsed };
        body.Children.Add(activityPickerHeaderSpace);
        activityPicker = new IslandActivityPicker(activity => SelectCompactActivity(activity),
            SelectCompactActivity,
            open =>
            {
                activityCombinationMenuOpen = open;
                RenderActivity();
            });
        body.Children.Add(activityPicker);
        var chrome = details = new IslandExpandedView
        {
            Width = OpenWidth - 2 * HorizontalInset,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, BottomInset),
            Visibility = Visibility.Hidden
        };
        chrome.Header.Height = HeaderHeight;
        chrome.CenterSpace.Width = new GridLength(CollapsedWidth + 16);
        arrival = new IslandArrival(chrome);
        sectionsButton = chrome.Sections;
        sectionsButton.Content = IslandNavigationIcon("sections");
        sectionsButton.Click += (_, _) =>
        {
            if (showingSections) ReturnToSection();
            else if (!BackFromMetric()) ShowSections();
        };
        pinButton = chrome.Pin;
        pinButton.Content = IslandNavigationIcon("pin");
        pinButton.Click += (_, _) => TogglePin();
        SetButtonLabel(pinButton, Text("IslandPin"));

        brightnessBand = chrome.BrightnessBand;
        controlsBand = chrome.ControlsBand;
        calendarNavigation = chrome.CalendarNavigation;
        BindCalendarAction(chrome.CalendarBack, "back", "IslandCalendarPreviousWeek", () => MoveCalendar(-1));
        BindCalendarAction(chrome.CalendarToday, "today", "IslandCalendarToday", () => MoveCalendar(0));
        BindCalendarAction(chrome.CalendarForward, "forward", "IslandCalendarNextWeek", () => MoveCalendar(1));
        BindCalendarAction(chrome.CalendarFile, "external", "IslandCalendarOpen",
            () => { if (calendarPage?.FilePath is { } file) Open(file); });

        pageTitle = chrome.PageTitle;
        sectionSearch = new IslandSectionSearch { AvailableWidth = Math.Max(1, HeaderLeadingRoom - 34) };
        sectionSearch.QueryChanged += query => { sectionQuery = query; if (showingSections) ShowSections(resetHighlight: true); };
        sectionSearch.FocusRequested += () => { if (!keyboardMode) OpenFromKeyboard(); };
        sectionSearch.OpenResultRequested += () => (page?.Content as IslandSectionGallery)?.HighlightedResult?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        sectionSearch.NavigateResultsRequested += (key, modifiers) => (page?.Content as IslandSectionGallery)?.Navigate(key, sectionQuery.Length > 0, modifiers);
        chrome.SearchSlot.Content = sectionSearch;

        calendarHeading = chrome.CalendarHeading;
        calendarHeading.SizeChanged += (_, _) => UpdateCalendarMonthLabel();
        calendarHeading.Click += (_, _) => SetCalendarMonth(!calendarShowingMonth);
        calendarHeading.ContextMenu = BuildCalendarMenu();
        downloadsHeading = chrome.DownloadsHeading;
        downloadsHeading.Click += (_, _) => ShowDownloadsFolderMenu();
        strip.PreviewMouseWheel += (_, args) =>
        {
            StepSection(args.Delta < 0 ? 1 : -1);
            args.Handled = true;
        };
        page = chrome.Page;
        pageScroller = chrome.PageScroller;
        pageScroller.MaxHeight = PageBudget;
        body.Children.Add(details);
        capsule.Child = body;
        capsule.ContextMenu = BuildIslandMenu();
        ShowSections();
        return capsule;
    }

    private static void BindCalendarAction(Button button, string symbol, string title, Action action)
    {
        button.Content = IslandNavigationIcon(symbol);
        button.Click += (_, _) => action();
        SetButtonLabel(button, Text(title));
    }

    private Button BuildDownloadActivity()
    {
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CollapsedWidth) });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        var leading = new DockPanel { ClipToBounds = true,
            Margin = new Thickness(CompactEdgeInset(DownloadArrowSize, DownloadArrowSize / 2), 0, DownloadNameTrailingInset, 0) };
        var arrow = DownloadStatusIcon(true, filled: true);
        arrow.Width = arrow.Height = DownloadArrowSize;
        arrow.Margin = new Thickness(0, 0, DownloadArrowGap, 0);
        DockPanel.SetDock(arrow, Dock.Left);
        leading.Children.Add(arrow);
        downloadActivityName = new MiddleEllipsisText(string.Empty)
        {
            FontSize = 11, FontWeight = FontWeights.Medium,
            Foreground = Dako.ThemeInk.Island, VerticalAlignment = VerticalAlignment.Center
        };
        leading.Children.Add(downloadActivityName);
        content.Children.Add(leading);
        var trailing = new Border { ClipToBounds = true, Padding = new Thickness(0, 0, CompactEdgeInset(12, 6), 0) };
        trailing.Child = new Viewbox
        {
            Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Right,
            Child = new IslandProgressSpinner()
        };
        Grid.SetColumn(trailing, 2);
        content.Children.Add(trailing);
        var button = new Button
        {
            Height = CollapsedHeight, Content = content, Visibility = Visibility.Collapsed,
            Style = OverlayHost.ShellStyle("IslandDownloadFileButton")
        };
        AutomationProperties.SetHelpText(button, Text("IslandDownloadOpenFolder"));
        button.Click += (_, _) => OpenCompactActivity(IslandSection.Downloads);
        return downloadActivityButton = button;
    }

    private IReadOnlyList<NotificationWidget> NotificationWidgets()
    {
        List<NotificationWidget> widgets =
        [
            new(Text("IslandTimer"), () => OpenCompactActivity(IslandSection.Timer),
                () => clock.Active ? clock.Display : null),
            new(Text("IslandNowPlaying"), () => OpenCompactActivity(IslandSection.Music),
                () => media?.Title)
        ];
        if (systemMonitor is not null && readSettings().InstalledFeatures.Contains(SystemMonitorFeature.Id))
            widgets.Add(new(Text("System"), () =>
            {
                ScheduleHover();
                ShowEmbedded(SystemMonitorFeature.Id, Text("System"), systemMonitor);
                SetExpanded(true);
            }, Preview: notificationMonitor));
        if (keepAwake?.Invoke() is { } awake)
            widgets.Add(new(Text("IslandKeepAwake"), awake.Open,
                () => awake.IsActive ? awake.Remaining?.ToString(@"hh\:mm\:ss") ?? Text("IslandKeepAwake") : null));
        return widgets;
    }

    private void OpenCompactActivity(IslandSection section)
    {
        ScheduleHover();
        ShowSection(section);
        SetExpanded(true);
    }
    private ContextMenu BuildIslandMenu()
    {
        var menu = new SurfaceContextMenu();
        var sections = new MenuItem { Header = Text(showingSections ? "IslandBackToSection" : "IslandShowSections") };
        sections.Click += (_, _) => { if (showingSections) ReturnToSection(); else ShowSections(); };
        menu.Items.Add(sections);
        var pin = new MenuItem { Header = Text(pinned ? "IslandUnpin" : "IslandPin"), IsCheckable = true, IsChecked = pinned };
        pin.Click += (_, _) => TogglePin();
        menu.Items.Add(pin);
        if (showSettings is not null)
        {
            var settings = new MenuItem { Header = Text("Settings") };
            settings.Click += (_, _) => showSettings();
            menu.Items.Add(settings);
        }
        var collapse = new MenuItem { Header = Text("IslandCollapse") };
        collapse.Click += (_, _) => { pinned = false; RenderActivity(); EndKeyboardMode(restoreFocus: true); SetExpanded(false); };
        menu.Items.Add(collapse);
        menu.Opened += (_, _) =>
        {
            islandMenuOpen = true;
            sections.Header = Text(showingSections ? "IslandBackToSection" : "IslandShowSections");
            pin.Header = Text(pinned ? "IslandUnpin" : "IslandPin");
            pin.IsChecked = pinned;
        };
        menu.Closed += (_, _) => { islandMenuOpen = false; ScheduleHover(); };
        return menu;
    }

    private static Image IslandNavigationIcon(string symbol)
    {
        var drawing = new DrawingGroup();
        var ink = symbol == "pin" ? Dako.ThemeInk.Island : Dako.ThemeInk.Brush("Island.LabelSecondary");
        var pen = new Pen(ink, 1.25) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (symbol == "sections")
        {
            foreach (double x in new[] { 1d, 7d })
                foreach (double y in new[] { 1d, 7d })
                    drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(x, y, 4, 4), 0.8, 0.8)));
        }
        else if (symbol == "back")
            drawing.Children.Add(new GeometryDrawing(null, pen, Dako.Icons.IconRegistry.CalendarBackMark));
        else if (symbol == "forward")
            drawing.Children.Add(new GeometryDrawing(null, pen, Dako.Icons.IconRegistry.CalendarForwardMark));
        else if (symbol == "today")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(6, 6), 5, 5)));
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(6, 6), 2, 2)));
        }
        else if (symbol == "external")
            drawing.Children.Add(new GeometryDrawing(null, pen, Dako.Icons.IconRegistry.CalendarExternalMark));
        else
        {
            drawing.Children.Add(new GeometryDrawing(ink, null, Dako.Icons.IconRegistry.PinFillMark));
            drawing.Children.Add(new GeometryDrawing(null, pen, Dako.Icons.IconRegistry.PinStemMark));
        }
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 12, Height = 12, IsHitTestVisible = false };
    }

    private void AnnounceStrip()
    {
        UIElement? notice = compactTimer?.Reading is { IsVisible: true } reading ? reading : strip;
        if (notice is { IsVisible: true } && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(notice)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    private static TextBlock Label(string title, double size, bool strong = false) => new()
    {
        Text = title, Foreground = strong ? Dako.ThemeInk.Island : Dako.ThemeInk.Brush("Island.LabelSecondary"), FontSize = size,
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static void SetButtonLabel(Button button, string label)
    {
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
    }

    private static Button Chip(string name, Action? action = null)
    {
        var button = new Button
        {
            Content = name, Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(2, 0, 2, 3),
            Background = Dako.ThemeInk.Brush("ShellInput"), Foreground = Dako.ThemeInk.Primary,
            BorderBrush = Dako.ThemeInk.Brush("ShellBorder"), Cursor = Cursors.Hand,
            Style = OverlayHost.ShellStyle("ShellButton")
        };
        if (action is not null)
            button.Click += (_, _) => action();
        return button;
    }
}
