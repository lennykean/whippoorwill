using System;
using System.Collections.Generic;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Win32;

internal interface IWin32Platform
{
    /// <summary>Reports the recipient handle and message ID immediately before dispatch.</summary>
    event Action<nint, int>? MessageSending;

    IDisposable EnterPerMonitorDpiAwareness();

    /// <summary>Raises timer resolution for short waits until the returned scope is disposed.</summary>
    IDisposable RaiseTimerResolution();

    IReadOnlyList<nint> EnumerateTopLevelWindows();

    bool IsWindowVisible(nint handle);

    bool IsWindowCloaked(nint handle);

    bool IsWindowMinimized(nint handle);

    bool IsWindowMaximized(nint handle);

    bool IsWindowEnabled(nint handle);

    /// <summary>Checks whether the window fully obscures the pixels beneath it.</summary>
    bool IsOpaque(nint handle);

    bool IsWindowHung(nint handle);

    bool IsWindowAnswering(nint handle);

    bool IsChildWindow(nint parent, nint child);

    int GetWindowProcessId(nint handle);

    int GetParentProcessId(int processId);

    string GetWindowText(nint handle);

    string GetClassName(nint handle);

    PixelRect? GetClientArea(nint handle);

    PixelRect? GetWindowBounds(nint handle);

    void ShowWindowNoActivate(nint handle, bool minimize);

    bool SetWindowBoundsNoActivate(
        nint handle,
        int? left,
        int? top,
        int? width,
        int? height,
        bool sendToBack = false);

    /// <summary>Returns the physical top-left client corner, including for mirrored windows.</summary>
    PixelPoint? GetClientOrigin(nint handle);

    /// <summary>Converts a screen pixel to the target's DPI and client coordinates for window messages.</summary>
    PixelPoint? ScreenToClient(nint handle, PixelPoint screenPoint);

    nint GetRootAncestor(nint handle);

    nint GetOwnerWindow(nint handle);

    nint GetForegroundWindow();

    /// <summary>Returns the target thread's focused window even when the thread is in the background.</summary>
    nint GetFocusedWindow(nint handle);

    nint WindowFromPoint(PixelPoint screenPoint);

    /// <summary>Checks whether a click would reach this window or one of its children.</summary>
    bool TakesClickAt(nint handle, PixelPoint screenPoint);

    /// <summary>Returns the direct child that would receive the click, or zero for the parent.</summary>
    nint FindChildAt(nint parent, PixelPoint screenPoint);

    /// <summary>Treats an unreadable edit control as protected.</summary>
    bool IsEditProtectedOrReadOnly(nint editHandle);

    /// <summary>Treats an unreadable edit control as a password field.</summary>
    bool IsEditPassword(nint editHandle);

    bool IsOwnerDrawButton(nint buttonHandle);

    bool TakesDoubleClicks(nint handle);

    TimeSpan GetDoubleClickTime();

    bool AreCloseEnoughForDoubleClick(nint handle, PixelPoint one, PixelPoint other);

    IWin32LayeredOverlay? CreateLayeredOverlay(int width, int height);

    bool PostMouseMove(
        nint handle,
        PixelPoint clientPoint,
        bool leftButtonDown = false,
        PointerModifiers modifiers = PointerModifiers.None);

    bool PostMouseButton(
        nint handle,
        PointerButton button,
        MouseButtonEvent eventKind,
        PixelPoint clientPoint,
        PointerModifiers modifiers = PointerModifiers.None);

    bool PostMouseWheel(nint handle, bool horizontal, int directionSign, PixelPoint screenPoint);

    bool PostButtonClick(nint handle);

    bool PostClose(nint handle);

    IReadOnlyList<MenuItem> ReadMenu(nint handle);

    bool PostMenuCommand(nint handle, int command);

    bool PostCharacter(nint handle, char character);

    bool PostKey(nint handle, int virtualKey, bool down);

    bool HasEditRoomFor(nint editHandle, int length, bool replacesAll);

    bool TryReplaceEditSelection(nint editHandle, string text);

    EditSelection? ReadEditSelection(nint editHandle);

    bool TrySelectAllEdit(nint editHandle);

    /// <summary>Queues select-all behind previously posted input.</summary>
    bool PostSelectAllEdit(nint editHandle);

    bool IsAllSelectedInEdit(nint editHandle);

    bool? CanUndoEdit(nint editHandle);

    bool TryUndoEdit(nint editHandle);

    PixelRect GetMonitorBounds(PixelPoint screenPoint);

    uint? GetLastInputTick();

    int? StartProcessNoActivate(string executablePath, IReadOnlyList<string>? arguments);
}
