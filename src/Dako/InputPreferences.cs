using System;
using System.Collections.Generic;

namespace Dako;

internal enum SideButtonAction { Default, Back, Forward, MiddleClick, MuteAudio }

internal sealed record InputPreferences
{
    public bool InvertVertical { get; init; }
    public bool InvertHorizontal { get; init; }
    public bool HorizontalWhileShift { get; init; }
    public bool LinearScroll { get; init; }
    public bool SmoothScroll { get; init; }
    public int SmoothScrollDelayMilliseconds { get; init; } = 18;
    public bool FastScrollWhileAlt { get; init; }
    public bool ZoomWhileAlt { get; init; }
    public int FastScrollMultiplier { get; init; } = 3;
    public bool SideButtons { get; init; }
    public SideButtonAction FirstSideButton { get; init; } = SideButtonAction.Back;
    public SideButtonAction SecondSideButton { get; init; } = SideButtonAction.Forward;
    public bool CapsLockSuper { get; init; }
    public bool DisableAcceleration { get; init; }
    public bool FocusFollowsMouse { get; init; }
    public int? FocusMouseDelayMilliseconds { get; init; }
    public bool? FocusMouseRaisesWindow { get; init; }
    public int ClickDebounceMilliseconds { get; init; }
    public int KeyDebounceMilliseconds { get; init; }
    public HashSet<string> ExcludedApps { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    internal bool UsesKeyboardHook => CapsLockSuper || KeyDebounceMilliseconds > 0;
    internal bool UsesMouseHook => InvertVertical || InvertHorizontal || HorizontalWhileShift || LinearScroll
        || SmoothScroll || ZoomWhileAlt || FastScrollWhileAlt || SideButtons || ClickDebounceMilliseconds > 0;
    internal bool UsesHooks => UsesKeyboardHook || UsesMouseHook;
}
