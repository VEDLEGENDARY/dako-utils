using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using static Dako.ShellStrings;

namespace Dako;

internal partial class FirstRunView : UserControl
{
    private readonly Action<HashSet<string>> complete;
    private readonly Choice[] choices;
    private bool reviewing;

    internal FirstRunView(Action<HashSet<string>> complete)
    {
        this.complete = complete;
        InitializeComponent();
        choices =
        [
            new(DynamicIslandFeature.Id, "ShowDynamicIsland", "FirstRunIslandDetail"),
            new(AppSwitcherFeature.Id, "FirstRunSwitcher", "FirstRunSwitcherDetail"),
            new(QuickToolsFeature.Id(QuickSurface.Command), "FirstRunCommand", "FirstRunCommandDetail"),
            new(ClipboardFeature.Id, "FirstRunClipboard", "FirstRunClipboardDetail"),
            new(CaptureFeature.Id, "FirstRunCapture", "FirstRunCaptureDetail")
        ];
        ChoiceList.ItemsSource = choices;
        UpdateStep();
        Loaded += (_, _) => FocusHeading();
    }

    private void Continue(object sender, RoutedEventArgs args)
    {
        if (!reviewing)
        {
            reviewing = true;
            UpdateStep();
            FocusHeading();
            return;
        }
        complete(choices.Where(item => item.Selected).Select(item => item.Id).ToHashSet(StringComparer.Ordinal));
    }

    private void Back(object sender, RoutedEventArgs args)
    {
        reviewing = false;
        UpdateStep();
        FocusHeading();
    }

    private void UpdateStep()
    {
        Heading.Text = Text(reviewing ? "FirstRunReview" : "FirstRunWelcome");
        Intro.Text = Text(reviewing ? "FirstRunReviewDetail" : "FirstRunChoose");
        AutomationProperties.SetHelpText(Heading, Intro.Text);
        BackButton.Content = Text("FirstRunBack");
        ContinueButton.Content = Text(reviewing ? "FirstRunFinish" : "FirstRunContinue");
        BackButton.Visibility = reviewing ? Visibility.Visible : Visibility.Collapsed;
        ChoiceList.Visibility = reviewing ? Visibility.Collapsed : Visibility.Visible;
        Review.Visibility = reviewing ? Visibility.Visible : Visibility.Collapsed;
        if (!reviewing)
            return;
        Review.Children.Clear();
        var selected = choices.Where(item => item.Selected).ToArray();
        Review.Children.Add(UtilityUi.Text(selected.Length == 0 ? Text("FirstRunNone") :
            string.Join(Environment.NewLine, selected.Select(item => "• " + item.Title))));
        if (selected.Any(item => item.Id == DynamicIslandFeature.Id))
        {
            AddPermissionLink("Camera", "CameraDetail", "ms-settings:privacy-webcam");
            AddPermissionLink("Notifications", "NotificationsDetail", "ms-settings:notifications");
        }
        if (selected.Any(item => item.Id == CaptureFeature.Id))
            AddPermissionLink("Microphone", "MicrophoneDetail", "ms-settings:privacy-microphone");
    }

    private void AddPermissionLink(string title, string detail, string target)
    {
        var link = UtilityUi.Button(Text(title), () => UtilityUi.ShellOpen(target));
        link.TabIndex = 0;
        AutomationProperties.SetHelpText(link, Text(detail));
        Review.Children.Add(link);
    }

    private void FocusHeading()
    {
        if (IsLoaded)
            Dispatcher.InvokeAsync(() => { if (IsVisible) Heading.Focus(); }, DispatcherPriority.Input);
    }

    internal sealed class Choice(string id, string title, string detail)
    {
        public string Id { get; } = id;
        public string Title { get; } = Text(title);
        public string Detail { get; } = Text(detail);
        public bool Selected { get; set; }
    }
}
