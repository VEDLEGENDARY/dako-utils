using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dako.NotificationCenter;

internal sealed class MonitorWidgetPreview : StackPanel
{
    private readonly TextBlock reading = new() { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Path cpu = new() { StrokeThickness = 2.6, IsHitTestVisible = false };
    private readonly Path memory = new() { StrokeThickness = 2, StrokeDashArray = new DoubleCollection([2, 2]), IsHitTestVisible = false };

    internal MonitorWidgetPreview()
    {
        reading.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        cpu.SetResourceReference(Shape.StrokeProperty, "Focus.Stroke");
        memory.SetResourceReference(Shape.StrokeProperty, "Label.Secondary");
        var plot = new Canvas { Width = 300, Height = 38, ClipToBounds = true };
        plot.Children.Add(memory);
        plot.Children.Add(cpu);
        Children.Add(reading);
        Children.Add(new Viewbox
        {
            Child = plot, Height = 24, MaxWidth = 116, Stretch = Stretch.Fill, IsHitTestVisible = false
        });
    }

    internal void Render(SystemReading current, IEnumerable<SystemReading> history)
    {
        string cpuText = current.Cpu is { } usage ? $"{usage:N0}%" : "—";
        string memoryText = MemoryPercent(current) is { } used ? $"{used:N0}%" : "—";
        reading.Text = $"CPU {cpuText}  ·  {ShellStrings.Text("SystemMemory")} {memoryText}";
        AutomationProperties.SetName(this, reading.Text);
        cpu.Data = MonitorGraph.BuildGeometry(history.Select(sample => sample.Cpu), 100);
        memory.Data = MonitorGraph.BuildGeometry(history.Select(MemoryPercent), 100);
    }

    private static double? MemoryPercent(SystemReading sample) =>
        sample.TotalMemory > 0 ? 100d * sample.UsedMemory / sample.TotalMemory : null;
}
