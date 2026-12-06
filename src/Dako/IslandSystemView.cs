using Dako.Motion;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Documents;
using static Dako.ShellStrings;

namespace Dako;

internal enum IslandMetricKind { Cpu, Gpu, Memory, Battery, Network, Disk, Power }
internal sealed record IslandMetricReading(IslandMetricKind Kind, string? Value, string? Detail = null,
    double? Level = null, bool Attention = false, bool ExternalPower = false);

internal sealed class IslandSystemView : Panel
{
    private static readonly IslandMetricKind[] MetricOrder = Enum.GetValues<IslandMetricKind>();
    private readonly Func<AppSettings> read;
    private readonly Action<IslandMetricKind> select;
    private readonly Dictionary<IslandMetricKind, MetricCard> cards = [];
    internal event Action? StructureChanged;
    internal IslandSystemView(Func<AppSettings> read, Action<IslandMetricKind> select) { this.read = read; this.select = select; }

    internal static string Title(IslandMetricKind kind) => kind switch
    {
        IslandMetricKind.Cpu => "CPU", IslandMetricKind.Gpu => "GPU", IslandMetricKind.Memory => Text("SystemMemory"),
        IslandMetricKind.Battery => Text("SystemBattery"), IslandMetricKind.Network => Text("IslandNetwork"),
        IslandMetricKind.Disk => Text("SystemDiskAvailable"), _ => Text("SystemPower")
    };

    internal void Render(SystemReading value)
    {
        var next = Readings(value, read().NetworkSpeedUnit);
        var order = next.Select(item => item.Kind).ToArray();
        bool changed = !Children.Cast<MetricCard>().Select(item => item.Kind).SequenceEqual(order);
        if (changed)
        {
            for (int index = Children.Count - 1; index >= 0; index--)
                if (!order.Contains(((MetricCard)Children[index]).Kind)) Children.RemoveAt(index);
            int position = 0;
            foreach (var reading in next)
            {
                if (!cards.TryGetValue(reading.Kind, out var card)) cards[reading.Kind] = card = new MetricCard(reading.Kind, select);
                // Metric order is fixed. Only optional cards enter or leave it.
                if (!Children.Contains(card)) Children.Insert(position, card);
                position++;
            }
            InvalidateMeasure();
        }
        foreach (var reading in next) cards[reading.Kind].Render(reading);
        if (changed) StructureChanged?.Invoke();
    }

    internal static IReadOnlyList<IslandMetricReading> Readings(SystemReading value, NetworkSpeedUnit unit)
    {
        var result = new List<IslandMetricReading>(MetricOrder.Length);
        foreach (var kind in MetricOrder)
            if (kind != IslandMetricKind.Battery || value.Battery is not null)
                result.Add(ReadMetric(kind, value, unit));
        return result;
    }

    internal static IslandMetricReading ReadMetric(IslandMetricKind kind, SystemReading value, NetworkSpeedUnit unit)
    {
        static double? Ratio(double? percent) => percent is { } number && double.IsFinite(number) ? Math.Clamp(number / 100, 0, 1) : null;
        static string? Percent(double? ratio) => ratio is { } number ? Math.Round(number * 100, MidpointRounding.AwayFromZero).ToString("F0") + "%" : null;
        if (kind == IslandMetricKind.Network)
            return new(kind, value.Receive is { } down && double.IsFinite(down) ? "↓ " + NetworkFormat.Rate(down, unit) : null,
                value.Send is { } up && double.IsFinite(up) ? "↑ " + NetworkFormat.Rate(up, unit) : null);
        if (kind == IslandMetricKind.Disk)
        {
            var free = value.DiskAvailable;
            double? fraction = (double?)free / value.DiskCapacity;
            return new(kind, free is { } bytes ? DiskBytes(bytes) : null, Level: fraction, Attention: fraction < .1);
        }
        if (kind == IslandMetricKind.Battery && value.Battery is { } battery)
        {
            double level = Math.Clamp(battery.Charge / 100d, 0, 1);
            return new(kind, Percent(level), Level: level, Attention: battery.State == "On battery" && battery.Charge <= 20,
                ExternalPower: battery.State is "Charging" or "Plugged in");
        }
        double? ratio = kind switch
        {
            IslandMetricKind.Cpu => Ratio(value.Cpu), IslandMetricKind.Gpu => Ratio(value.Gpu),
            IslandMetricKind.Memory when value.TotalMemory > 0 => Math.Clamp((double)value.UsedMemory / value.TotalMemory, 0, 1),
            _ => null
        };
        return new(kind, Percent(ratio), Level: ratio, Attention: ratio >= .85);
    }

    internal static string DiskBytes(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        double value = Math.Max(0, bytes); int unit = 0;
        while (value >= 1000 && unit < units.Length - 1) { value /= 1000; unit++; }
        return value.ToString(unit > 0 && value < 10 ? "F1" : "F0") + " " + units[unit];
    }

    internal static int[] Rows(int count, double width)
    {
        if (count <= 0) return [];
        double inset = Math.Ceiling(Math.Max(0, width) * .015) + 1;
        int columns = Math.Max(1, (int)Math.Floor((width - inset * 2 + 10) / 138));
        int rows = (count + columns - 1) / columns;
        return Enumerable.Range(0, rows).Select(row => count / rows + (row < count % rows ? 1 : 0)).ToArray();
    }

    internal double RequiredHeight(double width)
    {
        int rows = Rows(Children.Count, width).Length;
        return rows == 0 ? 0 : rows * 72 + (rows - 1) * 10 + 2 * (Math.Ceiling(width * .015) + 1);
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsFinite(available.Width) ? available.Width : 504;
        double inset = Math.Ceiling(width * .015) + 1;
        var rows = Rows(Children.Count, width);
        int index = 0;
        foreach (int count in rows)
            for (int column = 0; column < count; column++) Children[index++].Measure(new Size(Math.Max(0, (width - inset * 2 - (count - 1) * 10) / count), 72));
        return new Size(width, RequiredHeight(width));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double inset = Math.Ceiling(final.Width * .015) + 1;
        int index = 0, row = 0;
        foreach (int count in Rows(Children.Count, final.Width))
        {
            double width = Math.Max(0, (final.Width - inset * 2 - (count - 1) * 10) / count);
            for (int column = 0; column < count; column++) Children[index++].Arrange(new Rect(inset + column * (width + 10), inset + row * 82, width, 72));
            row++;
        }
        return final;
    }

    private sealed class MetricCard : Button
    {
        private readonly Dako.Controls.RollingText value = new(fontSize: 22, lineHeight: 26, weight: FontWeights.Medium);
        private readonly Dako.Controls.RollingText compact = new(fontSize: 15, lineHeight: 18, weight: FontWeights.Medium);
        private readonly MetricValueHost valueHost;
        private readonly Image icon;
        private readonly ImageSource? externalPowerIcon;
        private readonly ImageSource normalIcon;
        private readonly TextBlock detail;
        private readonly LevelMeter meter = new();
        internal IslandMetricKind Kind { get; }
        internal string Reading { get; private set; } = "";
        internal MetricCard(IslandMetricKind kind, Action<IslandMetricKind> select)
        {
            Kind = kind;
            Style = OverlayHost.ShellStyle("IslandSystemCard");
            Height = 72;
            var body = new StackPanel { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var title = new DockPanel();
            var secondary = Dako.ThemeInk.Brush("Island.LabelSecondary");
            icon = IslandControlTile.Icon(Symbol(kind), secondary);
            normalIcon = icon.Source;
            if (kind == IslandMetricKind.Battery) externalPowerIcon = IslandControlTile.Icon("batteryExternal", secondary).Source;
            icon.Width = icon.Height = 10; icon.Margin = new Thickness(0, 0, 4, 0);
            title.AddDocked(icon, Dock.Left);
            title.Children.Add(new TextBlock { Text = Title(kind), FontSize = 10, FontWeight = FontWeights.Medium,
                Foreground = secondary, TextTrimming = TextTrimming.CharacterEllipsis });
            body.Children.Add(title);
            valueHost = new MetricValueHost { Child = value, Height = 26, Margin = new Thickness(0, 6, 0, 0) };
            body.Children.Add(valueHost);
            detail = new TextBlock { FontSize = 11, Foreground = secondary,
                Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed, TextTrimming = TextTrimming.CharacterEllipsis };
            Typography.SetNumeralAlignment(detail, FontNumeralAlignment.Tabular);
            body.Children.Add(detail);
            meter.Margin = new Thickness(0, 6, 0, 0); body.Children.Add(meter);
            Content = body;
            AutomationProperties.SetName(this, Title(kind));
            Click += (_, _) => select(kind);
        }

        internal void Render(IslandMetricReading reading)
        {
            var old = Reading;
            Reading = string.Join(", ", new[] { reading.Value, reading.Detail }.Where(item => item is not null));
            icon.Source = reading.ExternalPower ? externalPowerIcon ?? normalIcon : normalIcon;
            var digits = reading.Detail is null ? value : compact;
            if (valueHost.Child != digits) { value.Stop(); compact.Stop(); valueHost.Child = digits; }
            valueHost.Height = reading.Detail is null ? 26 : 18;
            digits.Update(reading.Value ?? "…", countsDown: false);
            detail.Text = reading.Detail ?? "";
            detail.Visibility = reading.Detail is null ? Visibility.Collapsed : Visibility.Visible;
            meter.Visibility = reading.Detail is null && reading.Level is not null ? Visibility.Visible : Visibility.Collapsed;
            meter.Set(reading.Level ?? 0, reading.Attention);
            AutomationProperties.SetHelpText(this, Reading);
            if (old != Reading && UIElementAutomationPeer.FromElement(this) is { } peer)
                peer.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, Reading);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new MetricPeer(this);
        private sealed class MetricPeer(MetricCard owner) : ButtonAutomationPeer(owner), IValueProvider
        {
            public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Value ? this : base.GetPattern(pattern);
            public bool IsReadOnly => true;
            public string Value => owner.Reading;
            public void SetValue(string value) => throw new InvalidOperationException();
        }
    }

    private sealed class MetricValueHost : Decorator
    {
        private readonly ScaleTransform scale = new(1, 1);

        internal MetricValueHost() => ClipToBounds = true;

        protected override Size MeasureOverride(Size available)
        {
            if (Child is null) return default;
            Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return new Size(Math.Min(available.Width, Child.DesiredSize.Width), Math.Min(available.Height, Child.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size final)
        {
            if (Child is null) return final;
            var natural = Child.DesiredSize;
            double factor = natural.Width > 0 ? Math.Clamp(final.Width / natural.Width, .75, 1) : 1;
            scale.ScaleX = scale.ScaleY = factor;
            Child.RenderTransform = scale;
            Child.Arrange(new Rect(0, Math.Max(0, (final.Height - natural.Height * factor) / 2), natural.Width, natural.Height));
            return final;
        }
    }

    internal static string Symbol(IslandMetricKind kind) => kind switch
    {
        IslandMetricKind.Cpu => "cpu", IslandMetricKind.Gpu => "gpu", IslandMetricKind.Memory => "memory",
        IslandMetricKind.Battery => "battery", IslandMetricKind.Network => "network", IslandMetricKind.Disk => "disk", _ => "power"
    };

    private sealed class LevelMeter : FrameworkElement
    {
        private static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
            "Track", typeof(Brush), typeof(LevelMeter), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        private readonly ColorSpring ink;
        private readonly SpringDriver motion;
        private readonly SpringDriver peak;
        private double target;
        private bool alert;

        internal LevelMeter()
        {
            Height = 5;
            IsHitTestVisible = false;
            SetResourceReference(TrackProperty, "Island.Wash.Active");
            ink = new ColorSpring(this, ThemeInk.Color("Island.Label"));
            motion = new SpringDriver(0, Tokens.Tap, _ => InvalidateVisual(), .002);
            peak = new SpringDriver(0, Tokens.Settle, _ => InvalidateVisual(), .002);
            Loaded += (_, _) => { Theme.ThemeService.PaletteChanged += RefreshInk; RefreshInk(); };
            Unloaded += (_, _) => { Theme.ThemeService.PaletteChanged -= RefreshInk; Stop(); };
            IsVisibleChanged += (_, _) => { if (!IsVisible) Stop(); };
        }

        internal void Set(double value, bool alert)
        {
            this.alert = alert;
            RefreshInk();
            value = Math.Clamp(value, 0, 1);
            if (target == value) return;
            bool rise = value > target;
            target = value;
            if (!IsLoaded || !IsVisible || Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive)
            {
                Stop();
                return;
            }
            motion.To(value, rise ? Tokens.Tap : Tokens.Settle);
            if (value >= peak.Value) peak.SnapTo(value);
            else peak.To(value);
        }

        private void Stop()
        {
            motion.SnapTo(target);
            peak.SnapTo(target);
        }

        private void RefreshInk() => ink.Retarget(ThemeInk.Color(alert ? "Status.Warning" : "Island.Label"));

        protected override void OnRender(DrawingContext context)
        {
            context.DrawRoundedRectangle((Brush?)GetValue(TrackProperty), null, new Rect(0, 0, ActualWidth, 5), 2.5, 2.5);
            double level = Math.Clamp(motion.Value, 0, 1);
            double width = Math.Min(ActualWidth, Math.Max(level > 0 ? 5 : 0, ActualWidth * level));
            if (width > 0) context.DrawRoundedRectangle(ink.Brush, null,
                new Rect(0, 0, width, 5), 2.5, 2.5);
            if (ActualWidth > 1 && peak.Value - level > .008)
                context.DrawRectangle(ink.Brush, null, new Rect(Math.Clamp(ActualWidth * peak.Value, 0, ActualWidth - 1), 0, 1, 5));
        }
    }
}
