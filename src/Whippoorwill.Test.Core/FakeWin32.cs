using System;
using System.Collections.Generic;
using System.Threading;

using Microsoft.Extensions.DependencyInjection;

using Moq;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Test.Core;

/// <summary>Records input from the Windows services against a simulated background window.</summary>
internal sealed class FakeWin32 : IDisposable
{
    private static readonly nint OtherApp = 200;

    private readonly Mock<IWin32Platform> _platform = new();
    private readonly ServiceProvider _services;
    private bool _dpiAware;

    internal FakeWin32()
    {
        // Simulate different hit tests for callers with different DPI awareness.
        var dpi = new Mock<IDisposable>();
        dpi.Setup(x => x.Dispose()).Callback(() => _dpiAware = false);
        _platform.Setup(x => x.EnterPerMonitorDpiAwareness()).Callback(() => _dpiAware = true).Returns(dpi.Object);
        _platform.Setup(x => x.WindowFromPoint(It.IsAny<PixelPoint>())).Returns(() => _dpiAware ? Window.Handle : 0);
        _platform.Setup(x => x.IsOwnerDrawButton(It.IsAny<nint>())).Returns(true);
        _platform.Setup(x => x.GetClassName(It.IsAny<nint>())).Returns(() => ClassName);
        _platform.Setup(x => x.GetWindowProcessId(It.IsAny<nint>())).Returns(Window.ProcessId);
        _platform.Setup(x => x.GetWindowProcessId(OtherApp)).Returns(Window.ProcessId + 1);
        _platform.Setup(x => x.IsWindowEnabled(It.IsAny<nint>())).Returns(() => Enabled);
        _platform.Setup(x => x.IsWindowVisible(It.IsAny<nint>())).Returns(true);
        _platform.Setup(x => x.GetRootAncestor(It.IsAny<nint>()))
            .Returns((nint handle) => handle == Child ? Window.Handle : handle);
        _platform.Setup(x => x.EnumerateTopLevelWindows()).Returns(() => Popup == 0 ? [] : [Popup]);
        _platform.Setup(x => x.GetOwnerWindow(It.IsAny<nint>()))
            .Returns((nint handle) => handle == Popup ? Window.Handle : 0);
        _platform.Setup(x => x.GetWindowText(It.IsAny<nint>())).Returns(string.Empty);
        _platform.Setup(x => x.TakesClickAt(It.IsAny<nint>(), It.IsAny<PixelPoint>())).Returns(true);
        _platform.Setup(x => x.IsChildWindow(It.IsAny<nint>(), It.IsAny<nint>())).Returns(() => HasChild);

        // Keep the double-click interval longer than the simulated focus delay.
        _platform.Setup(x => x.GetDoubleClickTime()).Returns(TimeSpan.FromSeconds(2));
        _platform.Setup(x => x.AreCloseEnoughForDoubleClick(
                It.IsAny<nint>(), It.IsAny<PixelPoint>(), It.IsAny<PixelPoint>()))
            .Returns((nint _, PixelPoint one, PixelPoint other) =>
                Math.Abs(one.X - other.X) <= 4 && Math.Abs(one.Y - other.Y) <= 4);
        _platform.Setup(x => x.IsWindowAnswering(It.IsAny<nint>())).Returns(() => IsAnswering);
        _platform.Setup(x => x.FindChildAt(Window.Handle, It.IsAny<PixelPoint>())).Returns(() => Child);
        _platform.Setup(x => x.GetFocusedWindow(It.IsAny<nint>())).Returns(() => Focus);
        _platform.Setup(x => x.GetForegroundWindow()).Returns(() => Foreground);

        _platform.Setup(x => x.GetClientArea(It.IsAny<nint>()))
            .Returns(() => new PixelRect(0, 0, Width, Window.Height));
        _platform.Setup(x => x.GetClientOrigin(It.IsAny<nint>())).Returns(() => new PixelPoint(Left, 0));
        _platform.Setup(x => x.TakesDoubleClicks(It.IsAny<nint>())).Returns(() => TakesDoubleClicks);
        _platform.Setup(x => x.PostSelectAllEdit(It.IsAny<nint>())).Returns(() => Record("SelectAll"));
        _platform.Setup(x => x.IsAllSelectedInEdit(It.IsAny<nint>())).Returns(() => IsAllSelected);
        _platform.Setup(x => x.TrySelectAllEdit(It.IsAny<nint>())).Returns(() => Record("SelectAll"));
        _platform.Setup(x => x.CanUndoEdit(It.IsAny<nint>())).Returns(() => CanUndo);
        _platform.Setup(x => x.TryUndoEdit(It.IsAny<nint>())).Returns(() => Record("Undo"));
        _platform.Setup(x => x.ScreenToClient(It.IsAny<nint>(), It.IsAny<PixelPoint>()))
            .Returns((nint _, PixelPoint point) => new PixelPoint(point.X - Left, point.Y));
        _platform.Setup(x => x.ReadEditSelection(It.IsAny<nint>()))
            .Returns(() => new EditSelection(Selection, SelectionStart));

        _platform
            .Setup(x => x.PostMouseMove(
                It.IsAny<nint>(), It.IsAny<PixelPoint>(), It.IsAny<bool>(), It.IsAny<PointerModifiers>()))
            .Returns((nint _, PixelPoint _, bool down, PointerModifiers _) => Record(down ? "Drag" : "Move"));
        _platform
            .Setup(x => x.PostMouseButton(
                It.IsAny<nint>(),
                It.IsAny<PointerButton>(),
                It.IsAny<MouseButtonEvent>(),
                It.IsAny<PixelPoint>(),
                It.IsAny<PointerModifiers>()))
            .Returns((nint _, PointerButton button, MouseButtonEvent kind, PixelPoint _, PointerModifiers _) =>
                Record($"{kind}:{button}"));
        _platform
            .Setup(x => x.PostMouseWheel(It.IsAny<nint>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<PixelPoint>()))
            .Returns(() => Record("Wheel"));
        _platform.Setup(x => x.PostCharacter(It.IsAny<nint>(), It.IsAny<char>()))
            .Returns((nint _, char character) => Record($"Char:{character}"));
        _platform.Setup(x => x.PostKey(It.IsAny<nint>(), It.IsAny<int>(), It.IsAny<bool>()))
            .Returns((nint _, int key, bool down) => down ? Record($"Key:{key}") : Input.Count < AcceptedMessages);
        _platform.Setup(x => x.HasEditRoomFor(It.IsAny<nint>(), It.IsAny<int>(), It.IsAny<bool>())).Returns(true);
        _platform.Setup(x => x.TryReplaceEditSelection(It.IsAny<nint>(), It.IsAny<string>()))
            .Returns((nint _, string text) => Record($"Replace:{text}"));

        var clipboard = new Mock<ISystemClipboard>();
        clipboard.Setup(x => x.WriteText(It.IsAny<string>())).Callback((string text) => Record($"Clipboard:{text}"));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_platform.Object);
        services.AddSingleton<TimeProvider>(new InstantClock(() => OnDelay(), Cancellation.Token));
        services.AddSingleton(clipboard.Object);
        services.AddSingleton<ICursorOverlay>(Cursor);
        services.AddSingleton<IInputShare, FakeInputShare>();
        services.AddSingleton<ITraceSink, NullTraceSink>();
        services.AddWhippoorwillCore().AddWhippoorwillWindows();
        _services = services.BuildServiceProvider();
    }

    internal static WindowInfo Window { get; } =
        FakeDesktop.CreateWindow(100, "demo", "Demo", 400, 300) with { ProcessId = 42, ClassName = "DemoClass" };

    internal List<string> Input { get; } = [];

    internal long LastInputAt { get; private set; }

    internal int AcceptedMessages { get; set; } = int.MaxValue;

    internal string ClassName { get; set; } = Window.ClassName;

    internal bool Enabled { get; set; } = true;

    internal bool IsAnswering { get; set; } = true;

    internal bool IsAllSelected { get; set; } = true;

    internal bool TakesDoubleClicks { get; set; } = true;

    internal int Left { get; set; }

    internal int Width { get; set; } = Window.Width;

    internal bool HasChild { get; set; }

    internal nint Child { get; set; }

    internal nint Focus { get; set; } = Window.Handle;

    internal nint Popup { get; set; }

    internal nint Foreground { get; set; } = OtherApp;

    internal bool? CanUndo { get; set; }

    internal string Selection { get; set; } = string.Empty;

    internal uint SelectionStart { get; set; }

    internal NoopCursorOverlay Cursor { get; } = new();

    internal Action OnDelay { get; set; } = () => { };

    internal CancellationTokenSource Cancellation { get; } = new();

    public void Dispose()
    {
        Cancellation.Dispose();
        _services.Dispose();
    }

    internal T Get<T>()
        where T : notnull
    {
        return _services.GetRequiredService<T>();
    }

    internal void Pass(TimeSpan time)
    {
        Get<TimeProvider>().CreateTimer(_ => { }, null, time, Timeout.InfiniteTimeSpan);
    }

    private bool Record(string input)
    {
        if (Input.Count >= AcceptedMessages)
        {
            return false;
        }

        LastInputAt = Get<TimeProvider>().GetTimestamp();
        Input.Add(input);
        return true;
    }
}
