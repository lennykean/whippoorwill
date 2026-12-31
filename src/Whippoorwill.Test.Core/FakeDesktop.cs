using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Moq;

using Whippoorwill.Abstractions;
using Whippoorwill.Windows.Input;

namespace Whippoorwill.Test.Core;

internal sealed class FakeDesktop : IDisposable
{
    private readonly ServiceProvider _services;

    internal FakeDesktop(params WindowInfo[] windows)
        : this(new FakeInputShare(), windows)
    {
    }

    internal FakeDesktop(IInputShare share, params WindowInfo[] windows)
    {
        Windows = [.. windows];

        var catalog = new Mock<IWindowCatalog>();
        catalog.Setup(c => c.Enumerate()).Returns(() => [.. Windows]);
        catalog.Setup(c => c.Find(It.IsAny<nint>()))
            .Returns((nint handle) => Windows.FirstOrDefault(window => window.Handle == handle));
        catalog.Setup(c => c.IsHung(It.IsAny<nint>())).Returns(() => Hung);
        catalog.Setup(c => c.IsAnswering(It.IsAny<nint>())).Returns(() => !Busy);
        catalog.Setup(c => c.MayHaveStaleFrame(It.IsAny<WindowInfo>())).Returns(() => StaleFramePossible);
        catalog.Setup(c => c.IsEnabled(It.IsAny<nint>())).Returns(() => Enabled);
        catalog.Setup(c => c.ComesToFrontAsync(It.IsAny<WindowInfo>(), It.IsAny<CancellationToken>()))
            .Returns((WindowInfo window, CancellationToken _) => ValueTask.FromResult(ComesToFront(window)));

        var pointer = new Mock<IPointerDispatcher>();
        pointer
            .Setup(p => p.ClickAsync(
                It.IsAny<PointerTarget>(), It.IsAny<PointerClick>(), It.IsAny<CancellationToken>()))
            .Returns(async (PointerTarget target, PointerClick click, CancellationToken _) =>
            {
                Clicks.Add((target.Point, click));
                OnClick();
                await ClickEnd.ConfigureAwait(false);
                return new KeyboardTarget(target, 1);
            });

        var capture = new Mock<IScreenCapture>();
        capture.Setup(c => c.CaptureClientArea(It.IsAny<WindowInfo>())).Returns((WindowInfo window) => Capture(window));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(catalog.Object);
        services.AddSingleton(pointer.Object);
        services.AddSingleton<TimeProvider>(new InstantClock(() => OnDelay()));
        services.AddSingleton(capture.Object);
        services.AddSingleton<ICursorOverlay>(Cursor);
        services.AddSingleton(share);
        services.AddSingleton<ITraceSink, NullTraceSink>();
        services.AddSingleton(Mock.Of<ISystemClipboard>());
        services.AddSingleton(Mock.Of<IWindowController>());
        services.AddSingleton(Mock.Of<IMenuBar>());
        services.AddSingleton(Mock.Of<IAppLauncher>());
        services.AddSingleton(Mock.Of<IKeyboardDispatcher>());
        services.AddSingleton(Mock.Of<IWindowInspector>());
        services.AddWhippoorwillCore();
        _services = services.BuildServiceProvider();
    }

    internal List<WindowInfo> Windows { get; }

    internal bool Hung { get; set; }

    internal bool Busy { get; set; }

    internal bool StaleFramePossible { get; set; }

    internal bool Enabled { get; set; } = true;

    internal NoopCursorOverlay Cursor { get; } = new();

    internal Func<WindowInfo, bool> ComesToFront { get; set; } = _ => false;

    internal List<(PixelPoint Point, PointerClick Click)> Clicks { get; } = [];

    internal Action OnClick { get; set; } = () => { };

    internal Task ClickEnd { get; set; } = Task.CompletedTask;

    internal Action OnDelay { get; set; } = () => { };

    internal Func<WindowInfo, WindowImage?> Capture { get; set; } =
        window => new WindowImage(window.Width, window.Height, new byte[window.Width * window.Height * 4]);

    public void Dispose()
    {
        _services.Dispose();
    }

    internal static WindowInfo CreateWindow(int id, string app, string title, int width = 30, int height = 10)
    {
        return new WindowInfo(
            id,
            app,
            title,
            WindowKind.Window,
            Owner: 0,
            ProcessId: app.Length,
            "TestWindow",
            Minimized: false,
            Foreground: false,
            Left: 0,
            Top: 0,
            width,
            height);
    }

    internal void Open(int id, string app, WindowKind kind, int owner)
    {
        Windows.Add(CreateWindow(id, app, string.Empty) with { Kind = kind, Owner = owner });
    }

    /// <summary>Releases arguments and results held by recorded mock calls.</summary>
    internal void ForgetCalls()
    {
        Mock.Get(Get<IScreenCapture>()).Invocations.Clear();
        Mock.Get(Get<IPointerDispatcher>()).Invocations.Clear();
        Mock.Get(Get<IWindowInspector>()).Invocations.Clear();
    }

    internal T Get<T>()
        where T : notnull
    {
        return _services.GetRequiredService<T>();
    }

    internal ValueTask<ToolResult> CallAsync(string tool, string arguments)
    {
        return Get<IComputerUseEngine>().ExecuteAsync(tool, JsonElement.Parse(arguments));
    }
}
