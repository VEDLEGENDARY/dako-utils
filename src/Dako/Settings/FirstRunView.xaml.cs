using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using Dako.Motion;
using Dako.Controls;

namespace Dako;

internal sealed record FirstRunDraft(int Step, string[] Features, MotionLevel Motion, bool Rerun = false, string? Language = null);

internal partial class FirstRunView : UserControl
{
    private readonly Action<HashSet<string>, MotionLevel> complete;
    private readonly Choice[] choices;
    private readonly Action<FirstRunDraft>? saveProgress;
    private readonly bool rerun;
    private int step;
    private CultureInfo language;
    private MotionLevel level = Theme.Environment.Motion;
    private bool reviewing => step == 1;
    private bool showingMotion => step == 2;

    internal FirstRunView(Action<HashSet<string>> complete) : this((selected, _) => complete(selected)) { }

    internal static string[] ManagedFeatures => [DynamicIslandFeature.Id, AppSwitcherFeature.Id, QuickToolsFeature.Id(QuickSurface.Command),
        ClipboardFeature.Id, CaptureFeature.Id];

    internal FirstRunView(Action<HashSet<string>, MotionLevel> complete, FirstRunDraft? draft = null,
        Action<FirstRunDraft>? saveProgress = null)
    {
        this.complete = complete;
        this.saveProgress = saveProgress;
        rerun = draft?.Rerun == true;
        step = Math.Clamp(draft?.Step ?? 0, 0, 2);
        if (draft is { } state && Enum.IsDefined(state.Motion)) level = state.Motion;
        var languages = new[] { "en", "de", "es", "fr" }.Select(CultureInfo.GetCultureInfo)
            .Select(culture => new LanguageOption(culture, culture.TextInfo.ToTitleCase(culture.NativeName))).ToArray();
        var preferred = draft?.Language ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var selectedLanguage = languages.FirstOrDefault(item => item.Culture.Name == preferred) ?? languages[0];
        language = selectedLanguage.Culture;
        InitializeComponent();
        choices =
        [
            new(DynamicIslandFeature.Id, "ShowDynamicIsland", "FirstRunIslandDetail"),
            new(AppSwitcherFeature.Id, "FirstRunSwitcher", "FirstRunSwitcherDetail"),
            new(QuickToolsFeature.Id(QuickSurface.Command), "FirstRunCommand", "FirstRunCommandDetail"),
            new(ClipboardFeature.Id, "FirstRunClipboard", "FirstRunClipboardDetail"),
            new(CaptureFeature.Id, "FirstRunCapture", "FirstRunCaptureDetail")
        ];
        foreach (var choice in choices)
        {
            choice.Selected = draft?.Features?.Contains(choice.Id, StringComparer.Ordinal) == true;
            choice.Localize(language);
            choice.Changed = Persist;
        }
        ChoiceList.ItemsSource = choices;
        LanguageMenu.ItemsSource = languages;
        LanguageMenu.SelectedItem = selectedLanguage;
        LanguageMenu.SelectionChanged += (_, _) =>
        {
            if (LanguageMenu.SelectedItem is not LanguageOption next) return;
            language = next.Culture;
            foreach (var choice in choices) choice.Localize(language);
            BuildMotionExamples();
            UpdateStep();
            Persist();
        };
        BuildMotionExamples();
        UpdateStep();
        Loaded += (_, _) => { UpdateStep(); FocusHeading(); };
    }

    private void Continue(object sender, RoutedEventArgs args)
    {
        if (step < 2)
        {
            step++;
            Persist();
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
        Persist();
        UpdateStep();
        AnimateStep(reviewing ? Review : ChoiceList, -1);
        FocusHeading();
    }

    private string Text(string key) => ShellStrings.Text(key, language);

    private void UpdateStep()
    {
        AutomationProperties.SetName(LanguageMenu, Text("FirstRunLanguage"));
        LanguageMenu.ToolTip = Text("FirstRunLanguage");
        if (Window.GetWindow(this) is { } window) window.Title = Text("FirstRunWelcome");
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
        {
            AddPermissionLink("Microphone", "MicrophoneDetail", "ms-settings:privacy-microphone");
            Review.Children.Add(UtilityUi.Text(Text("ScreenCaptureDetail")));
        }
    }

    private void BuildMotionExamples()
    {
        MotionExamples.Children.Clear();
        foreach (var mode in Enum.GetValues<MotionLevel>())
        {
            var preview = FeaturePreview.Island(compact: true, attached: false, rounded: true);
            var group = new StackPanel { Margin = new Thickness(3) };
            var name = Text(DesktopSettingsModel.MotionKey(mode));
            var option = new RadioButton { Content = name, GroupName = "SetupMotion", IsChecked = level == mode };
            AutomationProperties.SetName(option, name);
            option.Checked += (_, _) => { level = mode; Persist(); FeaturePreview.Replay(preview, mode); };
            group.Children.Add(option);
            group.Children.Add(preview);
            group.Children.Add(SettingsSchema.Command(Text("FirstRunReplay"), () => FeaturePreview.Replay(preview, mode)));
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
        var link = (Button)SettingsSchema.Command(Text(title), () => UtilityUi.ShellOpen(target));
        link.TabIndex = 0;
        string explanation = Text(detail);
        AutomationProperties.SetHelpText(link, explanation);
        Review.Children.Add(link);
        Review.Children.Add(UtilityUi.Text(explanation));
    }

    private void FocusHeading()
    {
        if (IsLoaded)
            Dispatcher.InvokeAsync(() => { if (IsVisible) Heading.Focus(); }, DispatcherPriority.Input);
    }

    private void Persist() => saveProgress?.Invoke(new FirstRunDraft(step, choices.Where(item => item.Selected)
        .Select(item => item.Id).ToArray(), level, rerun, language.Name));

    private sealed record LanguageOption(CultureInfo Culture, string Name);

    internal sealed class Choice(string id, string title, string detail) : INotifyPropertyChanged
    {
        public string Id { get; } = id;
        public string Title { get; private set; } = string.Empty;
        public string Detail { get; private set; } = string.Empty;
        public event PropertyChangedEventHandler? PropertyChanged;

        internal void Localize(CultureInfo culture)
        {
            Title = ShellStrings.Text(title, culture);
            Detail = ShellStrings.Text(detail, culture);
            PropertyChanged?.Invoke(this, new(nameof(Title)));
            PropertyChanged?.Invoke(this, new(nameof(Detail)));
        }
        public FrameworkElement Preview { get; } = FeaturePreview.Make(id);
        private bool selected;
        internal Action? Changed { get; set; }
        public bool Selected
        {
            get => selected;
            set
            {
                if (selected == value) return;
                selected = value;
                Changed?.Invoke();
            }
        }
    }
}
