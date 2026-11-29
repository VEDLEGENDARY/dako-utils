using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Dako;

internal sealed record HotkeyChord(uint Modifiers, uint Key)
{
    internal static HotkeyChord Disabled { get; } = new(0, 0);

    internal bool Valid => this == Disabled || Key is >= 1 and <= byte.MaxValue && Modifiers is > 0 and <= 15;

    internal string Name => Key == 0 ? "Off" : string.Concat(
        (Modifiers & 2) != 0 ? "Ctrl+" : string.Empty,
        (Modifiers & 1) != 0 ? "Alt+" : string.Empty,
        (Modifiers & 4) != 0 ? "Shift+" : string.Empty,
        (Modifiers & 8) != 0 ? "Win+" : string.Empty,
        KeyInterop.KeyFromVirtualKey((int)Key).ToString());
}

internal sealed record ShortcutEntry(string Id, string Caption, HotkeyChord Default, HotkeyChord Current, bool Available);

internal sealed class HotkeyService : IDisposable
{
    private readonly HwndSource source = new(new HwndSourceParameters(Program.AppName + " Hotkeys")
    {
        ParentWindow = new IntPtr(-3)
    });
    private readonly Dictionary<int, Binding> bindings = new();
    private IReadOnlyDictionary<string, HotkeyChord> choices = new Dictionary<string, HotkeyChord>();
    private int nextId;
    private bool capturing;

    internal HotkeyService() => source.AddHook(OnMessage);

    internal IDisposable Register(string id, string caption, uint modifiers, uint key, Action action)
    {
        var original = new HotkeyChord(modifiers, key);
        var binding = new Binding(++nextId, id, caption, original, choices.GetValueOrDefault(id, original), action);
        bindings.Add(binding.NativeId, binding);
        TryRegister(binding, false);
        return new Registration(this, binding.NativeId);
    }

    internal IReadOnlyList<ShortcutEntry> List() => bindings.Values
        .Select(binding => new ShortcutEntry(binding.Id, binding.Caption, binding.Default, binding.Current, binding.Registered))
        .OrderBy(binding => binding.Caption, StringComparer.CurrentCultureIgnoreCase)
        .ToArray();

    internal string Describe(string id)
    {
        var item = bindings.Values.FirstOrDefault(binding => binding.Id == id);
        if (item is null)
            return "Shortcut unavailable";
        return item.Registered ? item.Current.Name : item.Current.Key == 0 ? "Shortcut off" : item.Current.Name + " unavailable";
    }

    internal void Configure(IReadOnlyDictionary<string, HotkeyChord> desired, bool strict)
    {
        var changed = bindings.Values.Where(binding => binding.Current != desired.GetValueOrDefault(binding.Id, binding.Default)
            || (binding.Failed && !strict)).ToArray();
        foreach (var binding in changed)
            Unregister(binding);
        foreach (var binding in changed)
            binding.Current = desired.GetValueOrDefault(binding.Id, binding.Default);
        foreach (var binding in changed)
            TryRegister(binding, strict);
        choices = desired;
    }

    internal void BeginCapture()
    {
        if (capturing)
            return;
        capturing = true;
        foreach (var binding in bindings.Values)
            Unregister(binding);
    }

    internal void EndCapture()
    {
        if (!capturing)
            return;
        capturing = false;
        foreach (var binding in bindings.Values)
            TryRegister(binding, false);
    }

    private void TryRegister(Binding binding, bool strict)
    {
        binding.Failed = false;
        if (capturing || binding.Current.Key == 0)
            return;
        binding.Registered = PInvoke.RegisterHotKey(new HWND(source.Handle), binding.NativeId,
            (HOT_KEY_MODIFIERS)(binding.Current.Modifiers | 0x4000), binding.Current.Key);
        if (binding.Registered)
            return;

        binding.Failed = true;
        var error = new Win32Exception(Marshal.GetLastWin32Error(),
            $"{binding.Current.Name} is already in use or reserved by Windows.");
        if (strict)
            throw error;
        SettingsStore.Log(error);
    }

    private void Unregister(Binding binding)
    {
        if (binding.Registered)
            PInvoke.UnregisterHotKey(new HWND(source.Handle), binding.NativeId);
        binding.Registered = false;
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && bindings.TryGetValue(wParam.ToInt32(), out var binding))
        {
            handled = true;
            var sequence = lParam.ToInt64();
            source.Dispatcher.BeginInvoke(() =>
            {
                if (binding.Registered && binding.Current.Key == (uint)(sequence >> 16)
                    && binding.Current.Modifiers == (uint)(sequence & 0xF))
                    binding.Action();
            });
        }
        return IntPtr.Zero;
    }

    private void Remove(int id)
    {
        if (bindings.Remove(id, out var binding))
            Unregister(binding);
    }

    public void Dispose()
    {
        foreach (var id in bindings.Keys.ToArray())
            Remove(id);
        source.Dispose();
    }

    private sealed class Binding(int nativeId, string id, string caption, HotkeyChord original, HotkeyChord current, Action action)
    {
        internal int NativeId { get; } = nativeId;
        internal string Id { get; } = id;
        internal string Caption { get; } = caption;
        internal HotkeyChord Default { get; } = original;
        internal HotkeyChord Current { get; set; } = current;
        internal Action Action { get; } = action;
        internal bool Registered { get; set; }
        internal bool Failed { get; set; }
    }

    private sealed class Registration(HotkeyService service, int id) : IDisposable
    {
        public void Dispose() => service.Remove(id);
    }
}
