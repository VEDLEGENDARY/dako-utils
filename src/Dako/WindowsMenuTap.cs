using System;

namespace Dako;

// Ordinary key-downs reach Windows immediately so Win+key and Win+mouse keep their native behavior.
internal sealed class WindowsMenuTap
{
    private const int TapLimitMilliseconds = 500;
    private int candidate;
    private long pressedAt;

    internal bool Released(InputHookService.InputEvent key, Func<int, bool> held, long now)
    {
        if ((key.Flags & 0x10) != 0) return false;
        if (key.Code is not (0x5B or 0x5C))
        {
            candidate = 0;
            return false;
        }
        if ((key.Flags & 0x80) != 0)
        {
            bool tap = candidate == key.Code && now - pressedAt < TapLimitMilliseconds;
            candidate = 0;
            return tap;
        }
        if (candidate == key.Code || held(key.Code))
        {
            candidate = 0;
            return false;
        }
        candidate = key.Code;
        pressedAt = now;
        for (int code = 1; code < 255; code++)
            if (code != key.Code && held(code))
            {
                candidate = 0;
                break;
            }
        return false;
    }

    internal bool Mouse(InputHookService.InputEvent mouse)
    {
        if (mouse.Message != 0x0200 && (mouse.Flags & 1) == 0) candidate = 0;
        return false;
    }
}
