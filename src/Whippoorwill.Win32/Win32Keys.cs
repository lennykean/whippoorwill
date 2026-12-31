using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Whippoorwill.Win32;

internal static class Win32Keys
{
    internal const int Enter = (int)VIRTUAL_KEY.VK_RETURN;

    /// <summary>Unassigned virtual key used to resume Chromium text input after a shortcut.</summary>
    internal const int Unassigned = 0xE8;

    internal static int Find(string name)
    {
        return name switch
        {
            [var single] => Find(char.ToUpperInvariant(single)),
            [var f, .. var number] when f is 'f' or 'F' && int.TryParse(number, out var n) && n is >= 1 and <= 12 =>
                (int)VIRTUAL_KEY.VK_F1 + n - 1,
            _ => (int)FindNamed(name)
        };
    }

    /// <summary>Maps supported keys to virtual key codes, returning zero for unknown keys.</summary>
    internal static int Find(char character)
    {
        var upper = char.ToUpperInvariant(character);
        return upper is >= 'A' and <= 'Z' or >= '0' and <= '9' or ' ' ? upper : 0;
    }

    internal static bool MayMoveFocus(int key)
    {
        return (VIRTUAL_KEY)key is VIRTUAL_KEY.VK_TAB or VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_ESCAPE;
    }

    internal static bool CanNavigatePage(int key)
    {
        return (VIRTUAL_KEY)key is VIRTUAL_KEY.VK_UP or VIRTUAL_KEY.VK_DOWN or VIRTUAL_KEY.VK_LEFT or
            VIRTUAL_KEY.VK_RIGHT or VIRTUAL_KEY.VK_PRIOR or VIRTUAL_KEY.VK_NEXT or
            (>= VIRTUAL_KEY.VK_F1 and <= VIRTUAL_KEY.VK_F12);
    }

    private static VIRTUAL_KEY FindNamed(string name)
    {
        return name.ToUpperInvariant() switch
        {
            "BACKSPACE" => VIRTUAL_KEY.VK_BACK,
            "TAB" => VIRTUAL_KEY.VK_TAB,
            "ENTER" or "RETURN" => VIRTUAL_KEY.VK_RETURN,
            "ESC" or "ESCAPE" => VIRTUAL_KEY.VK_ESCAPE,
            "SPACE" => VIRTUAL_KEY.VK_SPACE,
            "PAGEUP" => VIRTUAL_KEY.VK_PRIOR,
            "PAGEDOWN" => VIRTUAL_KEY.VK_NEXT,
            "END" => VIRTUAL_KEY.VK_END,
            "HOME" => VIRTUAL_KEY.VK_HOME,
            "LEFT" or "ARROWLEFT" => VIRTUAL_KEY.VK_LEFT,
            "UP" or "ARROWUP" => VIRTUAL_KEY.VK_UP,
            "RIGHT" or "ARROWRIGHT" => VIRTUAL_KEY.VK_RIGHT,
            "DOWN" or "ARROWDOWN" => VIRTUAL_KEY.VK_DOWN,
            "DELETE" => VIRTUAL_KEY.VK_DELETE,
            "INSERT" => VIRTUAL_KEY.VK_INSERT,
            _ => 0
        };
    }
}
