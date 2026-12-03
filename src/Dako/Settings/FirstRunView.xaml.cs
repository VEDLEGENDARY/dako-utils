using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using Dako.Motion;
using Dako.Controls;
using static Dako.ShellStrings;

namespace Dako;

internal partial class FirstRunView : UserControl
{
    private readonly Action<HashSet<string>, MotionLevel> complete;
    private readonly Choice[] choices;
    private int step;
    private MotionLevel level = Theme.Environment.Motion;
    private bool reviewing => step == 1;
    private bool showingMotion => step == 2;

    internal FirstRunView(Action<HashSet<string>> complete) : this((selected, _) => complete(selected)) { }

    internal FirstRunView(Action<HashSet<string>, MotionLevel> complete)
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
        BuildMotionExamples();
        UpdateStep();
        Loaded += (_, _) => FocusHeading();
    }

    private void Continue(object sender, RoutedEventArgs args)
    {
        if (step < 2)
        {
            step++;
            UpdateStep();
            AnimateStep(reviewing ? Review : MotionExamples, 1);
            FocusHeading();
            return;
        }
        complete(choices.Where(item => item.Selected).Select(item => item.Id).ToHashSet(StringComparer.Ordinal), level);
    }

    private void Back(object sender, RoutedEventArgs args)
    {
        step = Math.Max(0, step - 1);
        UpdateStep();
        AnimateStep(reviewing ? Review : ChoiceList, -1);
        FocusHeading();
    }

    private void UpdateStep()
    {
        Heading.Text = Text(showingMotion ? "MotionSetting" : reviewing ? "FirstRunReview" : "FirstRunWelcome");
        Intro.Text = Text(showingMotion ? "FirstRunMotionIntro" : reviewing ? "FirstRunReviewDetail" : "FirstRunChoose");
        AutomationProperties.SetHelpText(Heading, Intro.Text);
        BackButton.Content = Text("FirstRunBack");
        ContinueButton.Content = Text(showingMotion ? "FirstRunFinish" : "FirstRunContinue");
        BackButton.Visibility = step > 0 ? Visibility.Visible : Visibility.Collapsed;
        ChoiceList.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
        MotionExamples.Visibility = showingMotion ? Visibility.Visible : Visibility.Collapsed;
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

    private void BuildMotionExamples()
    {
        foreach (var mode in Enum.GetValues<MotionLevel>())
        {
            var preview = FeaturePreview.Island(compact: true, attached: false, rounded: true);
            var group = new StackPanel { Margin = new Thickness(3) };
            var name = Text(DesktopSettingsModel.MotionKey(mode));
            var option = new RadioButton { Content = name, GroupName = "SetupMotion", IsChecked = level == mode };
            AutomationProperties.SetName(option, name);
            option.Checked += (_, _) => { level = mode; FeaturePreview.Replay(preview, mode); };
            group.Children.Add(option);
            group.Children.Add(preview);
            group.Children.Add(UtilityUi.Button(Text("FirstRunReplay"), () => FeaturePreview.Replay(preview, mode)));
            MotionExamples.Children.Add(group);
        }
    }

    private void AnimateStep(FrameworkElement view, int direction)
    {
        if (!IsLoaded || !view.IsVisible) return;
        MotionEffects.Enter(view);
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive) return;
        var shift = new TranslateTransform();
        view.RenderTransform = shift;
        MotionEffects.Apply(shift, TranslateTransform.XProperty, SpringAnimation.Bake(Tokens.Settle, direction * 14, 0));
    }

    private void AddPermissionLink(string title, string detail, string target)
    {
        var link = UtilityUi.Button(Text(title), () =>
        {
            if (Enum.TryParse<Capability>(title, out var capability)) PermissionGuide.Open(capability, target);
            else UtilityUi.ShellOpen(target);
        });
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
        public FrameworkElement Preview { get; } = FeaturePreview.Make(id);
        public bool Selected { get; set; }
    }
}
