using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Whippoorwill.Test.Core;

/// <summary>Records commands dispatched through a classic menu bar.</summary>
internal sealed partial class MenuForm : Form
{
    internal const int SaveCommand = 41;
    internal const int FindCommand = 45;

    private const uint Grayed = 0x1;
    private const uint Checked = 0x8;
    private const uint Submenu = 0x10;
    private const int CommandMessage = 0x111;

    internal MenuForm()
    {
        var (bar, file, view, zoom) = (CreateMenu(), CreatePopupMenu(), CreatePopupMenu(), CreatePopupMenu());
        var (tools, off) = (CreatePopupMenu(), CreatePopupMenu());
        AppendMenu(file, 0, SaveCommand, "Save && &As...\tCtrl+S");
        AppendMenu(file, Grayed, 42, "&Print");
        AppendMenu(zoom, Checked, 43, "&Wrap");
        AppendMenu(tools, 0, 44, "Find...");
        AppendMenu(tools, 0, FindCommand, "Find");
        AppendMenu(off, 0, 46, "Wipe");
        AppendMenu(view, Submenu, zoom, "&Zoom");
        AppendMenu(bar, Submenu, file, "&File");
        AppendMenu(bar, Submenu, view, "&View");
        AppendMenu(bar, Submenu, tools, "&Tools");
        AppendMenu(bar, Submenu | Grayed, off, "&Off");
        SetMenu(Handle, bar);
    }

    internal List<int> Commands { get; } = [];

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == CommandMessage && m.LParam == 0)
        {
            Commands.Add((int)m.WParam);
        }

        base.WndProc(ref m);
    }

    [LibraryImport("user32.dll")]
    private static partial nint CreateMenu();

    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenu(nint menu, uint flags, nint item, string name);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetMenu(nint window, nint menu);
}
