using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace Whippoorwill.Win32;

/// <summary>Enumerates windows in z-order, with children following their parent.</summary>
internal static unsafe class Win32WindowList
{
    internal static List<HWND> GetTopLevel()
    {
        var windows = new List<HWND>();
        using var handle = new GCHandle<List<HWND>>(windows);
        PInvoke.EnumWindows(&Add, GCHandle<List<HWND>>.ToIntPtr(handle));
        return windows;
    }

    internal static List<HWND> GetChildren(HWND parent)
    {
        var windows = new List<HWND>();
        using var handle = new GCHandle<List<HWND>>(windows);
        PInvoke.EnumChildWindows(parent, &Add, GCHandle<List<HWND>>.ToIntPtr(handle));
        return windows;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static BOOL Add(HWND window, LPARAM list)
    {
        GCHandle<List<HWND>>.FromIntPtr(list).Target.Add(window);
        return true;
    }
}
