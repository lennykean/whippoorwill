using System;

using Microsoft.Extensions.DependencyInjection.Extensions;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows;
using Whippoorwill.Windows.Diagnostics;
using Whippoorwill.Windows.Input;
using Whippoorwill.Windows.Overlay;

#pragma warning disable IDE0130
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130

/// <summary>Windows desktop services for the computer-use engine.</summary>
public static class WhippoorwillWindowsServiceCollectionExtensions
{
    /// <summary>Registers the Windows implementations of the desktop interfaces.</summary>
    public static IServiceCollection AddWhippoorwillWindows(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IWin32Platform, Win32Platform>();
        services.TryAddSingleton<ISystemClipboard, Win32Clipboard>();
        services.TryAddSingleton<ITraceSink, JsonlTraceSink>();
        services.TryAddSingleton<ICursorOverlay, BirdCursorOverlay>();
        services.TryAddSingleton<ICursorPositionStore, FileCursorPositionStore>();
        services.TryAddSingleton<ICursorSessionRegistry, FileCursorSessionRegistry>();
        services.TryAddSingleton<IWindowCatalog, WindowCatalog>();
        services.TryAddSingleton<UiaTree>();
        services.TryAddSingleton<IWindowInspector, UiaWindowInspector>();
        services.TryAddSingleton<Win32Thumbnail>();
        services.TryAddSingleton<IScreenCapture, Win32WindowCapture>();
        services.TryAddSingleton<WindowHitTester>();
        services.TryAddSingleton<InputSender>();
        services.TryAddSingleton<IInputShare, InputShare>();
        services.TryAddSingleton<BrowserFocusReader>();
        services.TryAddSingleton<BrowserPageInvoker>();
        services.TryAddSingleton<NativeEditInput>();
        services.TryAddSingleton<UiaSelectionReader>();
        services.TryAddSingleton<IPointerDispatcher, PointerDispatcher>();
        services.TryAddSingleton<IKeyboardDispatcher, KeyboardDispatcher>();
        services.TryAddSingleton<IMenuBar, MenuBar>();
        services.TryAddSingleton<IWindowController, WindowController>();
        services.TryAddSingleton<IAppLauncher, AppLauncher>();
        return services;
    }
}
