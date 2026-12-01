using System;
using System.Runtime.InteropServices;

namespace Dako;

internal static class InputInjection
{
    internal static bool Held(int key) => GetAsyncKeyState(key) < 0;

    internal static bool Wheel(int delta, bool horizontal) => Send([
        new Packet { Type = 0, Data = new() { Mouse = new() { Flags = horizontal ? 0x1000u : 0x800u, Data = (uint)delta } } }
    ]) == 1;

    internal static bool AltWheelToControl(int delta)
    {
        const ushort alt = 0xA4;
        const ushort control = 0xA2;
        var wheel = new Packet { Type = 0, Data = new() { Mouse = new() { Flags = 0x800, Data = (uint)delta } } };
        return Held(control) || Held(0xA3)
            ? Send([Key(alt, true), wheel, Key(alt, false)]) == 3
            : Send([Key(alt, true), Key(control, false), wheel, Key(control, true), Key(alt, false)]) == 5;
    }

    internal static bool MiddleClick() => Send([
        new Packet { Type = 0, Data = new() { Mouse = new() { Flags = 0x20 } } },
        new Packet { Type = 0, Data = new() { Mouse = new() { Flags = 0x40 } } }
    ]) == 2;

    internal static bool KeyPress(ushort key) => Send([Key(key, false), Key(key, true)]) == 2;

    internal static bool ControlKeyPress(ushort key)
    {
        const ushort control = 0xA2;
        if (Held(control) || Held(0xA3))
            return KeyPress(key);
        return Send([Key(control, false), Key(key, false), Key(key, true), Key(control, true)]) == 4;
    }

    // Release Win after a neutral key so Explorer does not also open Start.
    internal static bool FinishMenuTap(ushort win) =>
        Send([Key(0xE8, false), Key(0xE8, true), Key(win, true)]) == 3;

    internal static bool OpenSearch() =>
        Send([Key(0x5B, false), Key(0x53, false), Key(0x53, true), Key(0x5B, true)]) == 4;

    internal static void KeyPressWithoutShift(ushort key)
    {
        const ushort leftShift = 0xA0;
        const ushort rightShift = 0xA1;
        bool left = Held(leftShift);
        bool right = Held(rightShift);
        if (left && right)
            Send([Key(leftShift, true), Key(rightShift, true), Key(key, false), Key(key, true),
                Key(leftShift, false), Key(rightShift, false)]);
        else if (left || right)
        {
            ushort shift = left ? leftShift : rightShift;
            Send([Key(shift, true), Key(key, false), Key(key, true), Key(shift, false)]);
        }
    }

    internal static bool SuperDown() => Send([Key(0xA2, false), Key(0xA4, false), Key(0xA0, false), Key(0x5B, false)]) == 4;

    internal static void SuperUp() => Send([Key(0x5B, true), Key(0xA0, true), Key(0xA4, true), Key(0xA2, true)]);

    internal static bool Text(string value, int erase = 0)
    {
        if (value.Length == 0 || value.Length > 16_384 || erase is < 0 or > 64)
            return false;
        var normalized = value.Replace("\r\n", "\n");
        var packets = new Packet[(normalized.Length + erase) * 2];
        for (var index = 0; index < erase; index++)
        {
            packets[index * 2] = Key(8, false);
            packets[index * 2 + 1] = Key(8, true);
        }
        for (var index = 0; index < normalized.Length; index++)
        {
            var position = (index + erase) * 2;
            var unit = normalized[index];
            if (unit == '\0')
                return false;
            packets[position] = Key(0, false, unit);
            packets[position + 1] = Key(0, true, unit);
        }

        return Send(packets) == packets.Length;
    }

    private static Packet Key(ushort key, bool up, ushort unicode = 0) => new()
    {
        Type = 1,
        Data = new()
        {
            Keyboard = new()
            {
                Key = key, Scan = unicode,
                Flags = (up ? 2u : 0u) | (unicode != 0 ? 4u : key is 0x5B or 0x5C or 0xA6 or 0xA7 or 0xAD ? 1u : 0u)
            }
        }
    };

    private static uint Send(Packet[] packets) => SendInput((uint)packets.Length, packets, Marshal.SizeOf<Packet>());

    [StructLayout(LayoutKind.Sequential)] private struct Packet { internal uint Type; internal InputData Data; }
    [StructLayout(LayoutKind.Explicit)] private struct InputData
    {
        [FieldOffset(0)] internal MouseData Mouse;
        [FieldOffset(0)] internal KeyData Keyboard;
    }
    [StructLayout(LayoutKind.Sequential)] private struct MouseData
    {
        private int dx, dy;
        internal uint Data, Flags;
        private uint time;
        private UIntPtr extraInfo;
    }
    [StructLayout(LayoutKind.Sequential)] private struct KeyData
    {
        internal ushort Key, Scan;
        internal uint Flags;
        private uint time;
        private UIntPtr extraInfo;
    }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Packet[] data, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}
