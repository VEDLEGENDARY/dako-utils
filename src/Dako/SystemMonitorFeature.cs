using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Drawing = System.Drawing;

namespace Dako;

internal enum TrayMetric { Off, Cpu, Gpu, Memory, SystemDrive, Battery }

internal sealed class SystemMonitorFeature(Func<AppSettings> readSettings, Action<AppSettings> save,
    Action<Drawing.Icon?, string> setTray, Action<string> notify) : IFeature
{
    internal const string Id = "system-monitor";
    private readonly MetricsHub metrics = new();
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private IDisposable? nextSample;
    private bool running;
    private readonly Queue<SystemReading> history = new();
    private readonly Dictionary<string, (int Samples, long LastNotice)> alerts = new();
    private SystemSampler? sampler;
    private Task<SystemReading>? pending;
    private readonly HashSet<MonitorView> visibleViews = [];
    private readonly NetworkSpeedTest speed = new();
    private readonly Dictionary<Action<SystemReading>, MetricDemand> islandViews = [];
    private Drawing.Icon? monitorIcon;
    private (TrayMetric Metric, int Level, int Percent) currentBadge;
    private (Color Plate, Color Fill)? currentBadgeColors;

    public void Start()
    {
        running = true;
        Theme.ThemeService.PaletteChanged += RefreshTray;
        Schedule();
    }

    public void Dispose()
    {
        running = false;
        Theme.ThemeService.PaletteChanged -= RefreshTray;
        nextSample?.Dispose();
        nextSample = null;
        speed.Dispose();
        islandViews.Clear();
        visibleViews.Clear();
        var last = sampler;
        sampler = null;
        if (last is not null)
        {
            if (pending is null)
                last.Dispose();
            else
                _ = pending.ContinueWith(_ => last.Dispose(), TaskScheduler.Default);
        }

        pending = null;
        history.Clear();
        alerts.Clear();
        RestoreTray();
    }

    public void SettingsChanged()
    {
        RefreshTray();
        if (!readSettings().MonitorAlerts)
            alerts.Clear();
        foreach (var view in visibleViews.ToArray())
        {
            view.Preferences.Refresh();
            if (history.Count > 0) Render(view, history.Last());
        }
        if (history.Count > 0)
            foreach (var render in islandViews.Keys.ToArray()) render(history.Last());
        Schedule();
    }

    private void RefreshTray()
    {
        if (SelectedMetric(readSettings()) == TrayMetric.Off) RestoreTray();
        else if (history.Count > 0) UpdateTray(history.Last());
    }

    private MetricDemand Demand()
    {
        var settings = readSettings();
        var mask = SelectedMetric(settings) switch
        {
            TrayMetric.Cpu => MetricDemand.Cpu, TrayMetric.Gpu => MetricDemand.Gpu,
            TrayMetric.Memory => MetricDemand.Memory, TrayMetric.SystemDrive => MetricDemand.Drive,
            TrayMetric.Battery => MetricDemand.Battery, _ => MetricDemand.None
        };
        if (settings.MonitorAlerts)
            mask |= MetricDemand.Cpu | MetricDemand.Memory | MetricDemand.Drive | MetricDemand.Battery;
        if (visibleViews.Count > 0)
            mask |= MetricDemand.Overview | MetricDemand.Processes;
        foreach (var demand in islandViews.Values)
            mask |= demand;
        return mask;
    }

    private void Schedule()
    {
        nextSample?.Dispose();
        nextSample = null;
        if (!running)
            return;
        var now = Environment.TickCount64;
        metrics.SetDemand(Demand(), now);
        if (pending is not null)
            return;
        if (metrics.Next is not { } due)
        {
            sampler?.Dispose();
            sampler = null;
            return;
        }
        sampler ??= new SystemSampler();
        nextSample = UiScheduler.Current.After(dispatcher, TimeSpan.FromMilliseconds(Math.Max(0, due - now)), Tick);
    }

    private async void Tick()
    {
        nextSample = null;
        var source = sampler;
        if (source is null || pending is not null)
            return;

        var requested = metrics.TakeDue(Environment.TickCount64);
        if (requested == MetricDemand.None)
        {
            Schedule();
            return;
        }
        var previous = history.Count > 0 ? history.Last() : EmptyReading;
        var task = Task.Run(() => source.Read(requested, previous));
        pending = task;
        try
        {
            var current = await task;
            if (sampler != source || Demand() == MetricDemand.None)
                return;
            history.Enqueue(current);
            if (history.Count > 45)
                history.Dequeue();
            foreach (var view in visibleViews.ToArray())
                Render(view, current);
            foreach (var render in islandViews.Keys.ToArray()) render(current);
            if (SelectedMetric(readSettings()) != TrayMetric.Off)
                UpdateTray(current);
            if (readSettings().MonitorAlerts)
                CheckAlerts(current, requested);
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            foreach (var view in visibleViews)
                view.Status.Text = "Some system readings are unavailable.";
        }
        finally
        {
            if (pending == task)
                pending = null;
            Schedule();
        }
    }

    private void CheckAlerts(SystemReading reading, MetricDemand sampled)
    {
        var settings = readSettings();
        if (sampled.HasFlag(MetricDemand.Cpu)) Alert("cpu", reading.Cpu >= settings.MonitorCpuAlertPercent, 4, $"CPU usage is at or above {settings.MonitorCpuAlertPercent}%.");
        if (sampled.HasFlag(MetricDemand.Memory)) Alert("memory", reading.TotalMemory > 0 && MemoryPercent(reading) >= settings.MonitorMemoryAlertPercent, 4,
            $"Memory usage is at or above {settings.MonitorMemoryAlertPercent}%.");
        if (sampled.HasFlag(MetricDemand.Drive)) Alert("disk", reading.DiskCapacity > 0 && reading.DiskCapacity - reading.DiskUsed < settings.MonitorDiskAlertGiB * (1L << 30),
            2, $"The system drive has less than {settings.MonitorDiskAlertGiB} GiB free.");
        if (sampled.HasFlag(MetricDemand.Battery)) Alert("battery", reading.Battery is { State: "On battery" } battery && battery.Charge <= settings.MonitorBatteryAlertPercent,
            1, $"Battery is at {settings.MonitorBatteryAlertPercent}% or lower.");
    }

    private void Alert(string key, bool active, int samples, string message)
    {
        var previous = alerts.GetValueOrDefault(key);
        var count = active ? Math.Min(previous.Samples + 1, samples) : 0;
        var now = Environment.TickCount64;
        var last = previous.LastNotice;
        if (count == samples && (last == 0 || now - last > 5 * 60 * 1000))
        {
            notify(message);
            last = now;
        }
        alerts[key] = (count, last);
    }

    private void UpdateTray(SystemReading current)
    {
        var metric = SelectedMetric(readSettings());
        var (name, value) = metric switch
        {
            TrayMetric.Cpu => ("CPU", current.Cpu),
            TrayMetric.Gpu => ("GPU", current.Gpu),
            TrayMetric.Memory => ("Memory", current.TotalMemory > 0 ? MemoryPercent(current) : null),
            TrayMetric.SystemDrive => ("System drive used", current.DiskCapacity > 0 ? current.DiskUsed * 100d / current.DiskCapacity : null),
            TrayMetric.Battery => ("Battery", current.Battery?.Charge),
            _ => ("", (double?)null)
        };
        var level = value is { } reading && double.IsFinite(reading)
            ? (int)Math.Clamp(Math.Round(reading / 5) * 5, 0, 100)
            : -1;
        var percent = level >= 0 ? (int)Math.Clamp(Math.Round(value!.Value), 0, 100) : -1;
        (Color Plate, Color Fill)? colors = level >= 0 ? TrayGaugeColors() : null;
        if (currentBadge == (metric, level, percent) && currentBadgeColors == colors)
            return;

        if (colors is not { } gaugeColors)
        {
            ReplaceTray(null, $"{Program.AppName} • {name} unavailable");
            currentBadge = (metric, level, percent);
            currentBadgeColors = null;
            return;
        }
        var tooltip = $"{Program.AppName} • {name} {percent}%";
        if (currentBadge.Metric == metric && currentBadge.Level == level && currentBadgeColors == gaugeColors)
        {
            setTray(monitorIcon, tooltip);
            currentBadge = (metric, level, percent);
            return;
        }
        ReplaceTray(CreateTrayGauge(level, gaugeColors), tooltip);
        currentBadge = (metric, level, percent);
        currentBadgeColors = gaugeColors;
    }

    internal static (Color Plate, Color Fill) TrayGaugeColors() => (ThemeInk.Color("TrayGauge.Plate"), ThemeInk.Color("TrayGauge.Fill"));

    internal static Drawing.Icon CreateTrayGauge(int level, (Color Plate, Color Fill) colors)
    {
        using var bitmap = new Drawing.Bitmap(32, 32);
        using var canvas = Drawing.Graphics.FromImage(bitmap);
        canvas.Clear(Drawing.Color.Transparent);
        using var background = new Drawing.SolidBrush(ToDrawing(colors.Plate));
        using var gauge = new Drawing.SolidBrush(ToDrawing(colors.Fill));
        canvas.FillEllipse(background, 0, 0, 32, 32);
        var height = (int)Math.Round(level / 5d);
        canvas.FillRectangle(gauge, 11, 25 - height, 10, Math.Max(2, height));
        var handle = bitmap.GetHicon();
        try
        {
            using var raw = Drawing.Icon.FromHandle(handle);
            return (Drawing.Icon)raw.Clone();
        }
        finally { DestroyIcon(handle); }

        static Drawing.Color ToDrawing(Color color) => Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    private void RestoreTray()
    {
        if (currentBadge.Metric == TrayMetric.Off)
            return;
        ReplaceTray(null, Program.AppName);
        currentBadge = default;
        currentBadgeColors = null;
    }

    private void ReplaceTray(Drawing.Icon? icon, string tooltip)
    {
        setTray(icon, tooltip);
        monitorIcon?.Dispose();
        monitorIcon = icon;
    }

    internal static TrayMetric SelectedMetric(AppSettings settings) =>
        settings.MonitorTrayMetric ?? (settings.MonitorTrayCpu ? TrayMetric.Cpu : TrayMetric.Off);

    public FrameworkElement SettingsView
    {
        get
        {
            var root = new StackPanel();
            root.Children.Add(Text(ShellStrings.Text("FeatureSystemMonitor"), 16));
            var preferences = new MonitorPreferences(readSettings, save);
            root.Children.Add(preferences);
            var status = Text(ShellStrings.Text("MonitorCollectingReadings"));
            root.Children.Add(status);
            var cpu = new MonitorGraph("CPU", "Data.Cpu");
            var gpu = new MonitorGraph("GPU", "Data.Gpu");
            var memory = new MonitorGraph(ShellStrings.Text("MetricMemory"), "Data.Memory");
            var network = new MonitorGraph(ShellStrings.Text("IslandNetwork"), "Data.Network");
            var diskGraph = new MonitorGraph(ShellStrings.Text("MetricDisk"), "Data.Disk");
            var diskText = Text("Disk");
            var networkDetails = Text("");
            var battery = Text("Power");
            var processes = Text("");
            foreach (var graph in new[] { cpu, gpu, memory })
                root.Children.Add(graph.Element);
            root.Children.Add(diskText);
            root.Children.Add(diskGraph.Element);
            root.Children.Add(network.Element);
            root.Children.Add(networkDetails);
            var copyIp = (Button)SettingsSchema.Command(ShellStrings.Text("UtilitySystemMonitorCopyLocalIP"), () =>
            {
                if (history.Count > 0 && history.Last().LocalIp is { } address)
                    Clipboard.SetText(address);
            });
            copyIp.IsEnabled = false;
            root.Children.Add(copyIp);
            root.Children.Add(battery);
            root.Children.Add(processes);
            var trayMetricTitle = ShellStrings.Text("MonitorTrayGauge");
            var choices = Enum.GetValues<TrayMetric>();
            var selected = SelectedMetric(readSettings());
            string MetricLabel(TrayMetric value) => value switch
            {
                TrayMetric.Cpu => "CPU",
                TrayMetric.Gpu => "GPU",
                TrayMetric.Memory => ShellStrings.Text("MetricMemory"),
                TrayMetric.SystemDrive => ShellStrings.Text("MonitorTraySystemDrive"),
                TrayMetric.Battery => ShellStrings.Text("MonitorTrayBattery"),
                _ => ShellStrings.Text("MotionOff")
            };
            root.Children.Add(SettingsSchema.Rows(SettingsSchema.Info(trayMetricTitle), SettingsSchema.Choice(trayMetricTitle,
                choices, selected, MetricLabel, value => save(readSettings() with
                { MonitorTrayMetric = value, MonitorTrayCpu = value == TrayMetric.Cpu }), () => SelectedMetric(readSettings()))));
            var metricSample = new ContentControl();
            void PreviewMetric(int index) => metricSample.Content = Dako.Controls.FeaturePreview.TrayGauge(
                choices[index], MetricLabel(choices[index]), 20 + index * 10);
            int previewMetric = Math.Max(0, Array.IndexOf(choices, selected));
            PreviewMetric(previewMetric);
            var previewTitle = ShellStrings.Text("TrayMetricPreview");
            root.Children.Add(SettingsSchema.Render(new SettingsSchema.Section(previewTitle,
                [SettingsSchema.Segmented(previewTitle, choices.Select(MetricLabel).ToArray(), previewMetric, PreviewMetric,
                    index => choices[index] switch
                    {
                        TrayMetric.Memory => "RAM",
                        TrayMetric.SystemDrive => ShellStrings.Text("MonitorTrayDiskShort"),
                        TrayMetric.Battery => ShellStrings.Text("MonitorTrayBatteryShort"),
                        _ => MetricLabel(choices[index])
                    })],
                () => metricSample)));
            var alertsToggle = SettingsSchema.ToggleControl(Dako.ShellStrings.Text("UtilitySystemMonitorSystemAlerts"), readSettings().MonitorAlerts,
                enabled => save(readSettings() with { MonitorAlerts = enabled }));
            root.Children.Add(alertsToggle);
            {
                var thresholds = UtilityUi.ToggleDetails(root, alertsToggle);
                var settings = readSettings();
                AddThreshold(thresholds, ShellStrings.Text("MonitorCpuAlert"), "%", [50, 60, 70, 80, 90, 95, 100], settings.MonitorCpuAlertPercent,
                    (value, current) => current with { MonitorCpuAlertPercent = value });
                AddThreshold(thresholds, ShellStrings.Text("MonitorMemoryAlert"), "%", [50, 60, 70, 80, 90, 95, 100], settings.MonitorMemoryAlertPercent,
                    (value, current) => current with { MonitorMemoryAlertPercent = value });
                AddThreshold(thresholds, ShellStrings.Text("MonitorDiskAlert"), " GiB", [1, 2, 5, 10, 20, 50, 100], settings.MonitorDiskAlertGiB,
                    (value, current) => current with { MonitorDiskAlertGiB = value });
                AddThreshold(thresholds, ShellStrings.Text("MonitorBatteryAlert"), "%", [5, 10, 15, 20, 25, 30, 40, 50], settings.MonitorBatteryAlertPercent,
                    (value, current) => current with { MonitorBatteryAlertPercent = value });
            }
            root.Children.Add(new IslandSpeedTestCard(speed));
            var next = new MonitorView(root, status, cpu, gpu, memory, network, diskGraph, diskText, networkDetails,
                copyIp, battery, processes, preferences);
            root.IsVisibleChanged += (_, _) =>
            {
                if (root.IsVisible && running)
                {
                    visibleViews.Add(next);
                    preferences.Refresh();
                    if (history.Count > 0)
                        Render(next, history.Last());
                }
                else
                    visibleViews.Remove(next);
                Schedule();
            };
            if (history.Count > 0)
                Render(next, history.Last());
            return root;
        }
    }

    private void AddThreshold(StackPanel root, string label, string unit, int[] presets, int selected, Func<int, AppSettings, AppSettings> change)
    {
        var choices = presets.Append(selected).Distinct().Order().ToArray();
        root.Children.Add(SettingsSchema.Rows(SettingsSchema.Info(label), SettingsSchema.Choice(label, choices, selected,
            value => $"{value}{unit}", value =>
            {
                alerts.Clear();
                save(change(value, readSettings()));
            })));
    }

    internal FrameworkElement NetworkView
    {
        get
        {
            var root = new IslandNetworkView(speed, readSettings);
            void RenderNetwork(SystemReading value) => root.Render(value, history);
            TrackIslandView(root, RenderNetwork, MetricDemand.Network);
            return root;
        }
    }

    internal FrameworkElement IslandView(Action<IslandMetricKind> select)
    {
        var root = new IslandSystemView(readSettings, select);
        root.Render(history.Count > 0 ? history.Last() : EmptyReading);
        TrackIslandView(root, root.Render);
        return root;
    }

    internal FrameworkElement NotificationOverview()
    {
        var root = new NotificationCenter.MonitorWidgetPreview();
        void RenderOverview(SystemReading current) => root.Render(current, history);
        RenderOverview(history.Count > 0 ? history.Last() : EmptyReading);
        TrackIslandView(root, RenderOverview);
        return root;
    }

    internal FrameworkElement TrayOverview(Action<IslandMetricKind> select)
    {
        var root = new MenuPanel.TrayMonitorOverview(select);
        void RenderOverview(SystemReading current) => root.Render(current, history, readSettings().NetworkSpeedUnit);
        RenderOverview(history.Count > 0 ? history.Last() : EmptyReading);
        TrackIslandView(root, RenderOverview);
        return root;
    }

    internal FrameworkElement MetricView(IslandMetricKind kind)
    {
        if (kind == IslandMetricKind.Network) return NetworkView;
        var root = new IslandMetricDetailView(kind, readSettings);
        void RenderDetail(SystemReading value) => root.Render(value, history);
        RenderDetail(history.Count > 0 ? history.Last() : EmptyReading);
        TrackIslandView(root, RenderDetail, kind switch
        {
            IslandMetricKind.Cpu => MetricDemand.Cpu | MetricDemand.Processes,
            IslandMetricKind.Gpu => MetricDemand.Gpu,
            IslandMetricKind.Memory => MetricDemand.Memory,
            IslandMetricKind.Disk => MetricDemand.Drive | MetricDemand.DiskTraffic,
            IslandMetricKind.Battery => MetricDemand.Battery,
            _ => MetricDemand.Overview
        });
        return root;
    }

    private static SystemReading EmptyReading => new(null, null, 0, 0, 0, 0, null, null, null, null, 0, 0, null, null, []);
    private void TrackIslandView(FrameworkElement root, Action<SystemReading> render, MetricDemand demand = MetricDemand.Overview)
    {
        void Detach()
        {
            if (islandViews.Remove(render)) Schedule();
        }
        void Refresh()
        {
            if (root.IsLoaded && root.IsVisible && running)
            {
                if (islandViews.TryAdd(render, demand)) Schedule();
                if (history.Count > 0) render(history.Last());
            }
            else Detach();
        }
        root.Loaded += (_, _) => Refresh();
        root.IsVisibleChanged += (_, _) => Refresh();
        root.Unloaded += (_, _) => Detach();
    }

    private void Render(MonitorView panel, SystemReading value)
    {
        bool showScale = readSettings().MonitorGraphScale;
        panel.Status.Text = string.Empty;
        panel.Cpu.Set(value.Cpu is { } cpu ? $"CPU  {cpu:N0}%" : "CPU unavailable", history.Select(item => item.Cpu), 100, showScale ? "100%" : null);
        panel.Gpu.Set(value.Gpu is { } gpu ? $"GPU  {gpu:N0}%" : "GPU unavailable", history.Select(item => item.Gpu), 100, showScale ? "100%" : null);
        panel.Memory.Set(value.TotalMemory > 0 ? $"Memory  {Bytes(value.UsedMemory)} / {Bytes(value.TotalMemory)}" : "Memory unavailable",
            history.Select(item => item.TotalMemory > 0 ? MemoryPercent(item) : (double?)null), 100, showScale ? "100%" : null);
        panel.Disk.Text = value.DiskCapacity > 0
            ? $"Disk  {Bytes(value.DiskUsed)} / {Bytes(value.DiskCapacity)} · {Bytes(value.DiskCapacity - value.DiskUsed)} free"
            : "System drive capacity unavailable";
        var diskRates = history.Select(item => item.DiskRead + item.DiskWrite).ToArray();
        double diskPeak = NetworkFormat.Ceiling(Math.Max(1, diskRates.Max() ?? 0), NetworkSpeedUnit.Bytes);
        panel.DiskGraph.Set(value.DiskRead is { } read && value.DiskWrite is { } write
            ? $"Read {Bytes(read)}/s · Write {Bytes(write)}/s" : "Disk activity unavailable", diskRates, diskPeak,
            showScale ? NetworkFormat.Rate(diskPeak, NetworkSpeedUnit.Bytes) : null);
        var rates = history.Select(item => item.Receive + item.Send).ToArray();
        var unit = readSettings().NetworkSpeedUnit;
        string Rate(double? rate) => rate is { } number ? NetworkFormat.Rate(number, unit) : ShellStrings.Text("NetworkMeasuring");
        double networkPeak = NetworkFormat.Ceiling(Math.Max(1, rates.Max() ?? 0), unit);
        panel.Network.Set($"{ShellStrings.Text("IslandNetwork")}  ↓ {Rate(value.Receive)}   ↑ {Rate(value.Send)}", rates, networkPeak,
            showScale ? NetworkFormat.Rate(networkPeak, unit) : null);
        panel.NetworkDetails.Text = $"Session totals   ↓ {Bytes(value.Received)}   ↑ {Bytes(value.Sent)}"
            + $"\nRecent peak   ↓ {Rate(history.Max(item => item.Receive))}   ↑ {Rate(history.Max(item => item.Send))}"
            + (value.LocalIp is { } address ? $"\nLocal IP  {address}" : string.Empty);
        panel.CopyIp.IsEnabled = value.LocalIp is not null;
        panel.Battery.Text = value.Battery is { } battery
            ? $"Battery  {battery.Charge}% · {battery.State}"
                + (battery.Health is { } health ? $" · Health {health}%" : string.Empty)
                + (battery.RateMilliwatts is { } rate && rate != 0 ? $" · {Math.Abs((double)rate) / 1000:N1} W" : string.Empty)
                + (battery.LifetimeSeconds > 0 ? $" · {battery.LifetimeSeconds / 3600}:{battery.LifetimeSeconds / 60 % 60:00} remaining" : string.Empty)
                + (battery.RemainingMilliwattHours is >= 0 and var remaining && battery.FullMilliwattHours is > 0 and var full
                    ? $"\nStored energy  {remaining / 1000d:N1} / {full / 1000d:N1} Wh" : string.Empty)
            : "Power  No battery reported";
        panel.Processes.Text = value.Processes.Count == 0 ? string.Empty :
            "CPU apps\n" + string.Join("\n", value.Processes.Select(item => $"{item.Name}   {item.Cpu:N1}%   {Bytes(item.Memory)}"));
    }

    private static double MemoryPercent(SystemReading reading) => reading.TotalMemory == 0
        ? 0 : reading.UsedMemory * 100d / reading.TotalMemory;

    private static string Bytes(double bytes)
    {
        if (bytes >= 1L << 30) return $"{bytes / (1L << 30):N1} GB";
        if (bytes >= 1L << 20) return $"{bytes / (1L << 20):N1} MB";
        if (bytes >= 1L << 10) return $"{bytes / (1L << 10):N1} KB";
        return $"{bytes:N0} B";
    }

    private static TextBlock Text(string value, double size = 12) => new()
    {
        Text = value, Foreground = Dako.ThemeInk.Primary, FontSize = size, Margin = new Thickness(0, 2, 0, 3),
        TextWrapping = TextWrapping.Wrap
    };

    private sealed record MonitorView(StackPanel Root, TextBlock Status, MonitorGraph Cpu, MonitorGraph Gpu, MonitorGraph Memory,
        MonitorGraph Network, MonitorGraph DiskGraph, TextBlock Disk, TextBlock NetworkDetails, Button CopyIp,
        TextBlock Battery, TextBlock Processes, MonitorPreferences Preferences);

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
