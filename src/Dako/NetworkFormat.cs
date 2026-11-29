using System;

namespace Dako;

internal enum NetworkSpeedUnit { Bytes, Bits }

internal static class NetworkFormat
{
    private static readonly string[] ByteUnits = ["B", "KB", "MB", "GB", "TB", "PB"];
    private static readonly string[] BitUnits = ["bps", "Kbps", "Mbps", "Gbps", "Tbps", "Pbps"];
    private static readonly string[] CompactBytes = ["B", "K", "M", "G", "T", "P"];
    private static readonly string[] CompactBits = ["b", "Kb", "Mb", "Gb", "Tb", "Pb"];

    internal static string Bytes(double value) => Format(value, NetworkSpeedUnit.Bytes, false);
    internal static string Rate(double value, NetworkSpeedUnit unit) => Format(value, unit, false) + (unit == NetworkSpeedUnit.Bytes ? "/s" : "");
    internal static string Compact(double value, NetworkSpeedUnit unit) => Format(value, unit, true);

    private static string Format(double value, NetworkSpeedUnit unit, bool compact)
    {
        value = double.IsFinite(value) ? Math.Max(0, value) : 0;
        bool bits = unit == NetworkSpeedUnit.Bits;
        if (bits) value = Math.Min(value, double.MaxValue / 8) * 8;
        double step = bits ? 1000 : 1024;
        int index = 0;
        while (index < 5 && Round(value) >= step && (bits || index == 0 || value >= 10)) { value /= step; index++; }
        var units = compact ? bits ? CompactBits : CompactBytes : bits ? BitUnits : ByteUnits;
        double shown = index > 0 && value < 10 ? Math.Round(value, 1, MidpointRounding.AwayFromZero) : Round(value);
        string number = shown.ToString(index > 0 && value < 10 && (!compact || shown < 10) ? "F1" : "F0");
        return number + (compact ? "" : " ") + units[index];
    }

    private static double Round(double value) => Math.Round(value, MidpointRounding.AwayFromZero);

    internal static double Ceiling(double peak, NetworkSpeedUnit unit)
    {
        bool bits = unit == NetworkSpeedUnit.Bits;
        double target = bits ? peak * 8 : peak;
        for (int power = 0; power < 6; power++)
            foreach (double step in new[] { 1d, 2, 5, 10, 20, 50, 100, 200, 500 })
            {
                double value = step * Math.Pow(bits ? 1000 : 1024, power);
                if (value >= target) return bits ? value / 8 : value;
            }
        return peak;
    }
}
