using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dako;

internal enum CloseConfirmationMode { DoublePress, Hold, RequireShift }

internal sealed class QuitProtectionFeature(InputHookService input, Func<AppSettings> readSettings,
    Action<AppSettings> save) : IFeature
{
    internal const string Id = "quit-protection";
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private IDisposable? targetWatch;
    private Dictionary<uint, CloseConfirmationMode> protectedProcesses = new();
    private IDisposable? subscription;
    private IntPtr lastWindow;
    private int lastKey;
    private long lastPress;
    private readonly ConcurrentDictionary<int, bool> pressed = new();
    private Window? confirmation;
    private DispatcherTimer? confirmationTimer;
    private const int HoldMilliseconds = 650;
    private sealed record HoldRequest(IntPtr Window, uint Process, int Key);
    private HoldRequest? pendingHold;
    private CloseConfirmationMode lastMode;

    public void Start() => SettingsChanged();

    public void SettingsChanged()
    {
        var settings = readSettings();
        if (settings.ProtectedApps.Count > 0)
        {
            targetWatch ??= WindowCatalog.WatchForeground(RefreshTarget);
            subscription ??= input.Subscribe(Filter);
            RefreshTarget(WindowService.Foreground);
        }
        else
        {
            targetWatch?.Dispose();
            targetWatch = null;
            subscription?.Dispose();
            subscription = null;
            Volatile.Write(ref protectedProcesses, new());
        }
    }

    public void Dispose()
    {
        targetWatch?.Dispose();
        targetWatch = null;
        subscription?.Dispose();
        subscription = null;
        lastWindow = IntPtr.Zero;
        lastKey = 0;
        lastPress = 0;
        pressed.Clear();
        Volatile.Write(ref pendingHold, null);
        HideConfirmation();
    }

    private void RefreshProcesses() => RefreshTarget(WindowService.Foreground);

    private void RefreshTarget(IntPtr target)
    {
        var settings = readSettings();
        var next = new Dictionary<uint, CloseConfirmationMode>();
        if (target != IntPtr.Zero && WindowService.IsApplicationWindow(target))
        {
            var process = WindowService.ProcessId(target);
            if (WindowAppInfo.Executable(process) is { } path &&
                settings.ProtectedApps.Contains(path, StringComparer.OrdinalIgnoreCase))
                next.Add(process, settings.QuitProtectionAppModes.FirstOrDefault(entry =>
                    string.Equals(entry.Key, path, StringComparison.OrdinalIgnoreCase)) is { Key: not null } entry
                    ? entry.Value : ReadMode(settings));
        }
        Volatile.Write(ref protectedProcesses, next);
    }

    private bool Filter(InputHookService.InputEvent key)
    {
        if ((key.Flags & 0x10) != 0 || key.Code is not (0x73 or 0x57))
            return false;

        if (pressed.TryGetValue(key.Code, out var wasSwallowed))
        {
            if ((key.Flags & 0x80) != 0)
            {
                pressed.TryRemove(key.Code, out _);
                if (Volatile.Read(ref pendingHold) is { } pending && pending.Key == key.Code &&
                    ReferenceEquals(Interlocked.CompareExchange(ref pendingHold, null, pending), pending))
                    dispatcher.BeginInvoke(() => CancelHold(pending));
            }
            return wasSwallowed;
        }

        if ((key.Flags & 0x80) != 0 || !CloseModifiers(key.Code, (key.Flags & 0x20) != 0))
            return false;

        var window = WindowService.Foreground;
        uint process = WindowService.ProcessId(window);
        if (!Volatile.Read(ref protectedProcesses).TryGetValue(process, out var currentMode))
            return false;

        if (currentMode == CloseConfirmationMode.RequireShift)
        {
            // Shift may change the application's shortcut, so inject the original chord.
            pressed[key.Code] = true;
            if (InputInjection.Held(0x10))
            {
                InputInjection.KeyPressWithoutShift((ushort)key.Code);
                dispatcher.BeginInvoke(HideConfirmation);
            }
            else
                dispatcher.BeginInvoke(() => ShowConfirmation(window, key.Code, currentMode));
            return true;
        }

        if (InputInjection.Held(0x10))
            return false;

        if (currentMode == CloseConfirmationMode.Hold)
        {
            var pending = new HoldRequest(window, process, key.Code);
            Volatile.Write(ref pendingHold, pending);
            pressed[key.Code] = true;
            lastKey = key.Code;
            lastPress = 0;
            dispatcher.BeginInvoke(() => StartHold(pending));
            return true;
        }

        var now = Environment.TickCount64;
        var swallow = lastMode != currentMode || lastKey != key.Code || lastWindow != window ||
            lastPress == 0 || now - lastPress > 600;
        pressed[key.Code] = swallow;
        lastKey = key.Code;
        lastWindow = window;
        lastMode = currentMode;
        lastPress = swallow ? now : 0;
        if (swallow)
            dispatcher.BeginInvoke(() => ShowConfirmation(window, key.Code, currentMode));
        else
            dispatcher.BeginInvoke(HideConfirmation);
        return swallow;
    }

    private static bool CloseModifiers(int key, bool alt) =>
        !InputInjection.Held(0x5B) && !InputInjection.Held(0x5C) &&
        (key == 0x73 ? alt && !InputInjection.Held(0x11) : !alt && InputInjection.Held(0x11));

    private static CloseConfirmationMode ReadMode(AppSettings settings) =>
        settings.QuitProtectionDefaultMode is { } mode && Enum.IsDefined(mode) ? mode :
        settings.QuitProtectionHold ? CloseConfirmationMode.Hold : CloseConfirmationMode.DoublePress;

    private HoldRequest? shownHold;
    private void StartHold(HoldRequest pending)
    {
        if (!ReferenceEquals(Volatile.Read(ref pendingHold), pending) || subscription is null ||
            WindowService.Foreground != pending.Window)
            return;
        HideConfirmation();
        shownHold = pending;
        var label = pending.Key == 0x73 ? "Keep holding Alt+F4 to quit" : "Keep holding Ctrl+W to close";
        var body = new StackPanel { Margin = new Thickness(12, 8, 12, 8) };
        body.Children.Add(UtilityUi.Text(label));
        var progress = new ProgressBar { Height = 4, Minimum = 0, Maximum = HoldMilliseconds };
        body.Children.Add(progress);
        if (!WindowService.IsFullscreen(pending.Window))
        {
            confirmation = OverlayHost.Create("Quit and Close Protection", false, 270, 57);
            confirmation.Content = body;
            OverlayHost.SetClickThrough(confirmation, true);
            confirmation.Show();
        }
        var start = Environment.TickCount64;
        confirmationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        confirmationTimer.Tick += (_, _) =>
        {
            if (!ReferenceEquals(Volatile.Read(ref pendingHold), pending) || InputInjection.Held(0x10)
                || !CloseModifiers(pending.Key, InputInjection.Held(0x12))
                || WindowService.Foreground != pending.Window || WindowService.ProcessId(pending.Window) != pending.Process
                || !Volatile.Read(ref protectedProcesses).TryGetValue(pending.Process, out var method)
                || method != CloseConfirmationMode.Hold)
            {
                CancelHold(pending);
                return;
            }
            var elapsed = Environment.TickCount64 - start;
            progress.Value = elapsed;
            if (elapsed < HoldMilliseconds)
                return;

            if (ReferenceEquals(Interlocked.CompareExchange(ref pendingHold, null, pending), pending))
                InputInjection.KeyPress((ushort)pending.Key);
            HideConfirmation();
        };
        confirmationTimer.Start();
    }

    private void CancelHold(HoldRequest pending)
    {
        Interlocked.CompareExchange(ref pendingHold, null, pending);
        if (ReferenceEquals(shownHold, pending))
            HideConfirmation();
    }

    private void ShowConfirmation(IntPtr target, int key, CloseConfirmationMode currentMode)
    {
        if (subscription is null || WindowService.Foreground != target || WindowService.IsFullscreen(target)
            || !Volatile.Read(ref protectedProcesses).TryGetValue(WindowService.ProcessId(target), out var method)
            || method != currentMode)
            return;
        HideConfirmation();
        confirmation = OverlayHost.Create("Quit and Close Protection", false, 270, 60);
        confirmation.Content = new TextBlock
        {
            Text = currentMode == CloseConfirmationMode.RequireShift
                ? key == 0x73 ? "Press Shift+Alt+F4 to quit." : "Press Shift+Ctrl+W to close."
                : key == 0x73 ? "Press Alt+F4 again to quit." : "Press Ctrl+W again to close.",
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        OverlayHost.SetClickThrough(confirmation, true);
        confirmation.Show();
        confirmationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        confirmationTimer.Tick += (_, _) => HideConfirmation();
        confirmationTimer.Start();
    }

    private void HideConfirmation()
    {
        shownHold = null;
        confirmationTimer?.Stop();
        confirmationTimer = null;
        confirmation?.Close();
        confirmation = null;
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            panel.Children.Add(new TextBlock
            {
                Text = "Quit and Close Protection", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold
            });
            var list = new StackPanel();
            var modePicker = CreateModePicker("Default close confirmation method", false);
            modePicker.SelectedIndex = (int)ReadMode(readSettings());
            modePicker.SelectionChanged += (_, _) =>
            {
                var selected = (CloseConfirmationMode)modePicker.SelectedIndex;
                if (modePicker.SelectedIndex < 0)
                    return;
                save(readSettings() with { QuitProtectionDefaultMode = selected });
                RefreshProcesses();
                HideConfirmation();
            };
            panel.Children.Add(modePicker);
            var refresh = new Button { Content = "Refresh Open Apps", Margin = new Thickness(0, 4, 0, 4) };
            refresh.Click += (_, _) => Populate(list);
            panel.Children.Add(refresh);
            panel.Children.Add(list);
            Populate(list);
            return panel;
        }
    }

    private static ComboBox CreateModePicker(string name, bool includeDefault)
    {
        var picker = new ComboBox { Margin = new Thickness(0, 4, 0, 4) };
        System.Windows.Automation.AutomationProperties.SetName(picker, name);
        if (includeDefault)
            picker.Items.Add("Use default method");
        picker.Items.Add("Press the shortcut twice");
        picker.Items.Add("Hold the shortcut");
        picker.Items.Add("Add Shift to the shortcut");
        return picker;
    }

    private void Populate(StackPanel list)
    {
        list.Children.Clear();
        var settings = readSettings();
        var choices = new HashSet<string>(settings.ProtectedApps, StringComparer.OrdinalIgnoreCase);
        choices.UnionWith(settings.QuitProtectionAppModes.Keys);
        foreach (var window in WindowService.Enumerate())
            if (WindowAppInfo.Executable(window.ProcessId) is { } path)
                choices.Add(path);

        foreach (var path in choices.Order(StringComparer.OrdinalIgnoreCase))
        {
            var appName = System.IO.Path.GetFileNameWithoutExtension(path);
            var choice = new CheckBox
            {
                Content = appName,
                ToolTip = path,
                Foreground = Brushes.White,
                IsChecked = settings.ProtectedApps.Contains(path, StringComparer.OrdinalIgnoreCase)
            };
            var methodPicker = CreateModePicker($"Close confirmation method for {appName}", true);
            methodPicker.IsEnabled = choice.IsChecked == true;
            methodPicker.SelectedIndex = 0;
            foreach (var (appPath, method) in settings.QuitProtectionAppModes)
                if (StringComparer.OrdinalIgnoreCase.Equals(appPath, path) && Enum.IsDefined(method))
                    methodPicker.SelectedIndex = (int)method + 1;
            methodPicker.SelectionChanged += (_, _) =>
            {
                if (methodPicker.SelectedIndex < 0)
                    return;
                var current = readSettings();
                var updated = current.QuitProtectionAppModes
                    .Where(entry => !StringComparer.OrdinalIgnoreCase.Equals(entry.Key, path))
                    .ToDictionary(entry => entry.Key, entry => entry.Value);
                if (methodPicker.SelectedIndex > 0)
                    updated[path] = (CloseConfirmationMode)(methodPicker.SelectedIndex - 1);
                save(current with { QuitProtectionAppModes = updated });
                RefreshProcesses();
                HideConfirmation();
            };
            choice.Click += (_, _) =>
            {
                var current = readSettings();
                var updated = new HashSet<string>(current.ProtectedApps, StringComparer.OrdinalIgnoreCase);
                if (choice.IsChecked == true)
                    updated.Add(path);
                else
                    updated.Remove(path);
                save(current with { ProtectedApps = updated });
                methodPicker.IsEnabled = choice.IsChecked == true;
                RefreshProcesses();
            };
            list.Children.Add(choice);
            list.Children.Add(methodPicker);
        }
    }
}
