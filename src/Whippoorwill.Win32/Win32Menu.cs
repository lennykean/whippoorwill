using System;
using System.Collections.Generic;
using System.Linq;

using Whippoorwill.Abstractions;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Whippoorwill.Win32;

internal static unsafe class Win32Menu
{
    private const int DeepestLevel = 8;
    private const uint TimeoutMs = 1000;

    internal static List<MenuItem> Read(HWND window)
    {
        var items = new List<MenuItem>();
        var menu = PInvoke.GetMenu(window);
        if (menu != HMENU.Null && !WantsPositions(menu))
        {
            Notify(window, PInvoke.WM_INITMENU, menu, 0);
            AddItems(window, menu, string.Empty, 0, isEnabled: true, items);
        }

        return items;
    }

    private static void AddItems(HWND window, HMENU menu, string path, int level, bool isEnabled, List<MenuItem> items)
    {
        for (var position = 0; position < PInvoke.GetMenuItemCount(menu); position++)
        {
            var (name, shortcut) = ReadName(menu, position);
            if (name.Length == 0)
            {
                continue;
            }

            var itemPath = path.Length == 0 ? name : $"{path} > {name}";
            var state = (MENU_ITEM_FLAGS)PInvoke.GetMenuState(menu, (uint)position, MENU_ITEM_FLAGS.MF_BYPOSITION);
            var canChoose = isEnabled && (state & (MENU_ITEM_FLAGS.MF_GRAYED | MENU_ITEM_FLAGS.MF_DISABLED)) == 0;
            var submenu = PInvoke.GetSubMenu(menu, position);
            if (submenu != HMENU.Null)
            {
                if (level < DeepestLevel)
                {
                    Notify(window, PInvoke.WM_INITMENUPOPUP, submenu, position);
                    AddItems(window, submenu, itemPath, level + 1, canChoose, items);
                }

                continue;
            }

            items.Add(new MenuItem(
                (int)PInvoke.GetMenuItemID(menu, position),
                itemPath,
                shortcut,
                canChoose,
                Checked: (state & MENU_ITEM_FLAGS.MF_CHECKED) != 0));
        }
    }

    /// <summary>Checks whether the menu dispatches by position instead of command ID.</summary>
    private static bool WantsPositions(HMENU menu)
    {
        var info = new MENUINFO { cbSize = (uint)sizeof(MENUINFO), fMask = MENUINFO_MASK.MIM_STYLE };
        return PInvoke.GetMenuInfo(menu, &info) && (info.dwStyle & MENUINFO_STYLE.MNS_NOTIFYBYPOS) != 0;
    }

    /// <summary>Sends the menu notifications that let applications populate items on demand.</summary>
    private static void Notify(HWND window, uint message, HMENU menu, int position)
    {
        _ = PInvoke.SendMessageTimeout(
            window,
            message,
            new WPARAM((nuint)(nint)menu.Value),
            new LPARAM(position),
            SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG,
            TimeoutMs,
            null);
    }

    /// <summary>Separates the tab-delimited shortcut and decodes mnemonic ampersands.</summary>
    private static (string Name, string? Shortcut) ReadName(HMENU menu, int position)
    {
        const int capacity = 256;
        var buffer = stackalloc char[capacity];
        var length = PInvoke.GetMenuString(
            menu, (uint)position, new PWSTR(buffer), capacity, MENU_ITEM_FLAGS.MF_BYPOSITION);
        var parts = new string(buffer, 0, length).Split('\t', 2);
        var names = parts[0].Split("&&").Select(part => part.Replace("&", string.Empty, StringComparison.Ordinal));
        return (string.Join('&', names).Trim(), parts is [_, var keys] ? keys : null);
    }
}
