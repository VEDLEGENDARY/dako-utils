using System;
using System.Collections.Generic;

namespace Dako;

internal sealed class InputFilters(Action<IntPtr, int, bool> smoothTail)
{
    private readonly Dictionary<int, ButtonState> mouse = new();
    private readonly Dictionary<int, ButtonState> keyboard = new();
    private bool capsHeld;
    private bool capsUsed;
    private bool superActive;
    private int heldSideButtons;

    internal bool Keyboard(InputHookService.InputEvent input, InputPreferences settings, bool allowed)
    {
        if ((input.Flags & 0x10) != 0)
            return false;
        var release = (input.Flags & 0x80) != 0;
        if (input.Code == 0x14 && (capsHeld || (allowed && settings.CapsLockSuper)))
        {
            if (release)
            {
                if (!capsHeld)
                    return false;
                capsHeld = false;
                if (superActive)
                    InputInjection.SuperUp();
                else if (!capsUsed)
                    InputInjection.KeyPress(0x14);
                superActive = capsUsed = false;
            }
            else if (!capsHeld)
                capsHeld = true;
            return true;
        }

        if (Debounce(keyboard, input.Code, release, allowed && input.Code is >= 0x30 and <= 0x5A
            ? settings.KeyDebounceMilliseconds : 0, Environment.TickCount64))
            return true;

        if (capsHeld && !release && !capsUsed)
        {
            capsUsed = true;
            if (allowed && !ModifiersHeld())
            {
                superActive = InputInjection.SuperDown();
                if (!superActive)
                    InputInjection.SuperUp();
            }
        }

        return false;
    }

    private static bool ModifiersHeld() => InputInjection.Held(0x10) || InputInjection.Held(0x11)
        || InputInjection.Held(0x12) || InputInjection.Held(0x5B) || InputInjection.Held(0x5C);

    internal bool Mouse(InputHookService.InputEvent input, InputPreferences settings, IntPtr target)
    {
        if ((input.Flags & 1) != 0)
            return false;
        var allowed = target != IntPtr.Zero;
        if (input.Message is 0x20B or 0x20C)
        {
            var button = (input.Code >> 16) & 0xffff;
            var bit = button is 1 or 2 ? 1 << button : 0;
            if ((heldSideButtons & bit) != 0)
            {
                if (input.Message == 0x20C)
                    heldSideButtons &= ~bit;
                return true;
            }
            if (input.Message == 0x20B && allowed && settings.SideButtons && bit != 0 &&
                RunSideButton(button == 1 ? settings.FirstSideButton : settings.SecondSideButton))
            {
                heldSideButtons |= bit;
                return true;
            }
        }

        if (input.Message is >= 0x201 and <= 0x208 and not 0x203 and not 0x206)
        {
            var release = input.Message is 0x202 or 0x205 or 0x208;
            return Debounce(mouse, (input.Message - 0x201) / 3, release,
                allowed ? settings.ClickDebounceMilliseconds : 0, Environment.TickCount64);
        }

        if (!allowed || input.Message is not (0x20A or 0x20E))
            return false;
        var previous = (int)(short)(input.Code >> 16);
        var horizontal = input.Message == 0x20E;
        if (!horizontal && settings.ZoomWhileAlt && InputInjection.Held(0xA4) && !InputInjection.Held(0xA5))
            return InputInjection.AltWheelToControl(previous);
        var next = TransformWheel(previous, horizontal, settings, InputInjection.Held(0x10), InputInjection.Held(0x12));
        if (next.Delta == 0 || (!settings.SmoothScroll && next == (previous, horizontal)))
            return false;

        if (!settings.SmoothScroll || Math.Abs(next.Delta) < 120)
            return InputInjection.Wheel(next.Delta, next.Horizontal);

        var first = next.Delta / 2;
        if (!InputInjection.Wheel(first, next.Horizontal))
            return false;
        smoothTail(target, next.Delta - first, next.Horizontal);
        return true;
    }

    private static bool RunSideButton(SideButtonAction action) => action switch
    {
        SideButtonAction.Back => InputInjection.KeyPress(0xA6),
        SideButtonAction.Forward => InputInjection.KeyPress(0xA7),
        SideButtonAction.MiddleClick => InputInjection.MiddleClick(),
        SideButtonAction.MuteAudio => InputInjection.KeyPress(0xAD),
        _ => false
    };

    internal static (int Delta, bool Horizontal) TransformWheel(int delta, bool horizontal, InputPreferences settings,
        bool shift, bool alt)
    {
        if (horizontal ? settings.InvertHorizontal : settings.InvertVertical)
            delta = -delta;
        if (!horizontal && settings.HorizontalWhileShift && shift)
        {
            horizontal = true;
            delta = -delta;
        }
        if (settings.LinearScroll && Math.Abs(delta) >= 120)
            delta = Math.Sign(delta) * 120;
        if (settings.FastScrollWhileAlt && alt)
            delta = (int)Math.Clamp((long)delta * settings.FastScrollMultiplier, short.MinValue, short.MaxValue);
        return (delta, horizontal);
    }

    private static bool Debounce(Dictionary<int, ButtonState> history, int key, bool release, int milliseconds, long now)
    {
        var state = history.GetValueOrDefault(key);
        if (release)
        {
            if (!state.Down)
                return false;
            history[key] = new(false, false, state.Suppressed ? state.LastAcceptedRelease : now);
            return state.Suppressed;
        }
        if (state.Down)
            return state.Suppressed;
        if (milliseconds == 0)
        {
            history.Remove(key);
            return false;
        }

        var block = state.LastAcceptedRelease is { } last && now - last < milliseconds;
        history[key] = new(true, block, state.LastAcceptedRelease);
        return block;
    }

    internal void Reset()
    {
        if (superActive)
            InputInjection.SuperUp();
        capsHeld = capsUsed = superActive = false;
        heldSideButtons = 0;
        mouse.Clear();
        keyboard.Clear();
    }

    private readonly record struct ButtonState(bool Down, bool Suppressed, long? LastAcceptedRelease);
}
