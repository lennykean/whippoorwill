using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;
using Whippoorwill.Win32;
using Whippoorwill.Windows.Overlay;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class BirdCursorOverlayTests
{
    private static readonly WindowInfo Target = FakeDesktop.CreateWindow(100, "demo", "Demo", 400, 300);

    private readonly WhippoorwillOptions _options = new();
    private readonly SessionContext _sessions = new();
    private Mock<IWin32Platform> _win32 = null!;
    private Mock<ICursorSessionRegistry> _registry = null!;
    private MemoryCursorPositionStore _positions = null!;
    private FakeLayeredOverlay _window = null!;
    private BirdCursorOverlay _subject = null!;

    [SetUp]
    public void SetUp()
    {
        _options.Cursor.Speed = 10;
        _options.Cursor.IdleHideMs = 5000;
        _window = new FakeLayeredOverlay();
        _positions = new MemoryCursorPositionStore();

        _win32 = new Mock<IWin32Platform>();
        _win32.Setup(x => x.CreateLayeredOverlay(It.IsAny<int>(), It.IsAny<int>())).Returns(() => _window);
        _win32.Setup(x => x.GetMonitorBounds(It.IsAny<PixelPoint>())).Returns(new PixelRect(0, 0, 1920, 1080));

        _registry = new Mock<ICursorSessionRegistry>();
        _registry
            .Setup(x => x.Acquire(It.IsAny<string>(), It.IsAny<int>()))
            .Returns(Mock.Of<ICursorSessionLease>());

        _subject = new BirdCursorOverlay(
            _win32.Object,
            _positions,
            _registry.Object,
            _sessions,
            Options.Create(_options),
            new NullTraceSink());
    }

    [TearDown]
    public void TearDown()
    {
        _subject.Dispose();
        _window.Dispose();
    }

    [Test]
    public async Task VisitAsync_StrikesOncePerClick_AndStoresThePosition()
    {
        var act = new CursorAct("Triple click", new PointerClick(Count: 3, IntervalMs: 40));

        using (var visit = await _subject.VisitAsync(Place(120, 80), act, CancellationToken.None).ConfigureAwait(false))
        {
            await visit.WaitForStrokeAsync(2, CancellationToken.None).ConfigureAwait(false);
            await visit.WaitForStrokeAsync(3, CancellationToken.None).ConfigureAwait(false);
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_window.Frames, Is.GreaterThan(3));
        Assert.That(ReadLastPosition(), Is.EqualTo(new PixelPoint(120, 80)));
    }

    [Test]
    public async Task VisitAsync_Recovers_WhenAFrameCouldNotBePresented()
    {
        _window.CanPresent = false;
        var first = await TryVisitAsync().ConfigureAwait(false);
        _window.CanPresent = true;
        var second = await TryVisitAsync().ConfigureAwait(false);

        Assert.That(new[] { first, second }, Is.EqualTo(new[] { ToolErrors.CursorUnavailable, null }));
    }

    [Test]
    public async Task VisitAsync_Recovers_WhenTheOverlayWindowCouldNotBeCreated()
    {
        _win32.SetupSequence(x => x.CreateLayeredOverlay(It.IsAny<int>(), It.IsAny<int>()))
            .Returns((IWin32LayeredOverlay?)null)
            .Returns(_window);

        var first = await TryVisitAsync().ConfigureAwait(false);
        var second = await TryVisitAsync().ConfigureAwait(false);

        Assert.That(new[] { first, second }, Is.EqualTo(new[] { ToolErrors.CursorUnavailable, null }));
    }

    [Test]
    public async Task VisitAsync_FliesAgain_WhenTheBirdHasFadedOut()
    {
        _options.Cursor.IdleHideMs = 0;

        await VisitAsync().ConfigureAwait(false);
        var hidden = SpinWait.SpinUntil(() => _window.Closed == 1, TimeSpan.FromSeconds(5));
        await VisitAsync().ConfigureAwait(false);

        Assert.That(hidden, Is.True);
    }

    [Test]
    public async Task VisitAsync_TakesTurns_WhenCallsOfASessionOverlap()
    {
        var click = new CursorAct("Click", new PointerClick());
        var first = await _subject.VisitAsync(Place(120, 80), click, CancellationToken.None).ConfigureAwait(false);
        var others = new[] { 300, 20 }
            .Select(x => _subject.VisitAsync(Place(x, 20), click, CancellationToken.None).AsTask())
            .ToArray();

        await Task.WhenAny(Task.WhenAny(others), Task.Delay(100)).ConfigureAwait(false);
        var landedEarly = others.Count(visit => visit.IsCompleted);
        first.Dispose();
        foreach (var visit in others)
        {
            (await visit.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false)).Dispose();
        }

        Assert.That(landedEarly, Is.Zero);
    }

    [Test]
    public async Task VisitAsync_LetsTheNextOneGo_WhenACallIsCancelledInFlight()
    {
        _options.Cursor.Speed = 1;
        using var cancellation = new CancellationTokenSource();
        var click = new CursorAct("Click", new PointerClick());
        var cancelled = _subject.VisitAsync(Place(120, 80), click, cancellation.Token).AsTask();
        SpinWait.SpinUntil(() => _window.Frames > 0, TimeSpan.FromSeconds(5));
        await cancellation.CancelAsync().ConfigureAwait(false);

        Assert.CatchAsync<OperationCanceledException>(() => cancelled);
        await VisitAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task VisitAsync_UsesOneBirdPerSession()
    {
        await VisitAsync().ConfigureAwait(false);
        foreach (var session in new[] { "explorer", "planner", "explorer" })
        {
            using var current = _sessions.Enter(session);
            await VisitAsync().ConfigureAwait(false);
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_window.Closed, Is.Zero);
        _registry.Verify(x => x.Acquire("default", 0), Times.Once());
        _registry.Verify(x => x.Acquire("explorer", 0), Times.Once());
        _registry.Verify(x => x.Acquire("planner", 0), Times.Once());
    }

    [Test]
    public async Task VisitAsync_AsksForTheSameSlotAgain_WhenTheBirdHasFadedOut()
    {
        _options.Cursor.IdleHideMs = 0;
        _registry
            .Setup(x => x.Acquire(It.IsAny<string>(), It.IsAny<int>()))
            .Returns(Mock.Of<ICursorSessionLease>(lease => lease.Slot == 2));

        await VisitAsync().ConfigureAwait(false);
        var hidden = SpinWait.SpinUntil(() => _window.Closed == 1, TimeSpan.FromSeconds(5));
        await VisitAsync().ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(hidden, Is.True);
        _registry.Verify(x => x.Acquire("default", 0), Times.Once());
        _registry.Verify(x => x.Acquire("default", 2), Times.Once());
    }

    [TestCase("", 0xFFCF7950)]
    [TestCase("explorer", 0xFF3FB4C0)]
    public async Task VisitAsync_TintsTheBird_OnlyWhenTheAgentHasAName(string session, uint foldedWing)
    {
        _win32.Setup(x => x.WindowFromPoint(It.IsAny<PixelPoint>())).Returns(Target.Handle);
        _win32.Setup(x => x.GetRootAncestor(Target.Handle)).Returns(Target.Handle);
        _registry
            .Setup(x => x.Acquire(It.IsAny<string>(), It.IsAny<int>()))
            .Returns(Mock.Of<ICursorSessionLease>(lease => lease.Slot == 1));

        using (_sessions.Enter(session))
        {
            await VisitAsync().ConfigureAwait(false);
        }

        Assert.That(() => _window.Contains(foldedWing), Is.True.After(5000, 10));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void IsDesktopShared_ReportsWhetherAnotherProcessShowsABird(bool shared)
    {
        _registry.Setup(x => x.HasOtherProcess()).Returns(shared);

        Assert.That(_subject.IsDesktopShared(), Is.EqualTo(shared));
    }

    [Test]
    public async Task VisitAsync_StoresWhereADragEnded()
    {
        var drag = new CursorAct("Drag", Pull: new PixelPoint(50, 20));
        var visit = await _subject.VisitAsync(Place(100, 100), drag, CancellationToken.None).ConfigureAwait(false);
        visit.Pull(50, 20);
        visit.Dispose();
        var framesBefore = _window.Frames;
        SpinWait.SpinUntil(() => _window.Frames > framesBefore + 2, TimeSpan.FromSeconds(5));

        Assert.That(ReadLastPosition, Is.EqualTo(new PixelPoint(150, 120)));
    }

    [Test]
    public async Task BarrelRollAsync_ReturnsAtItsEnd()
    {
        await _subject.BarrelRollAsync(1, CancellationToken.None).ConfigureAwait(false);

        Assert.That(_window.Frames, Is.GreaterThan(3));
    }

    [Test]
    public void Dispose_BreaksOffAFlight()
    {
        _options.Cursor.Speed = 0.1;
        var visit = TryVisitAsync();
        Assert.That(SpinWait.SpinUntil(() => _window.Frames > 0, TimeSpan.FromSeconds(5)), Is.True);

        _subject.Dispose();

        Assert.That(async () => await visit.ConfigureAwait(false), Is.EqualTo(ToolErrors.CursorUnavailable));
    }

    private static PointerTarget Place(int x, int y)
    {
        return new PointerTarget(Target, new PixelPoint(x, y));
    }

    private PixelPoint? ReadLastPosition()
    {
        _subject.Dispose();
        return _positions.Saved?.Position;
    }

    private async Task VisitAsync()
    {
        var act = new CursorAct("Click", new PointerClick(IntervalMs: 40));
        (await _subject.VisitAsync(Place(120, 80), act, CancellationToken.None).ConfigureAwait(false)).Dispose();
    }

    private async Task<string?> TryVisitAsync()
    {
        try
        {
            await VisitAsync().ConfigureAwait(false);
            return null;
        }
        catch (ToolException e)
        {
            return e.Error;
        }
    }

    private sealed class FakeLayeredOverlay : IWin32LayeredOverlay
    {
        private readonly uint[] _drawn = GC.AllocateArray<uint>(
            BirdRenderer.TextBounds.Width * BirdRenderer.TextBounds.Height,
            pinned: true);

        private volatile uint[] _shown = [];
        private volatile int _frames;
        private volatile int _closed;

        public nint Pixels => Marshal.UnsafeAddrOfPinnedArrayElement(_drawn, 0);

        internal bool CanPresent { get; set; } = true;

        internal int Frames => _frames;

        internal int Closed => _closed;

        public bool Present(PixelRect part, PixelPoint place, byte opacity)
        {
            _shown = [.. _drawn];
            _frames++;
            return CanPresent;
        }

        public bool BringToFront()
        {
            return true;
        }

        public void Wait(EventWaitHandle wake, int milliseconds)
        {
            wake.WaitOne(milliseconds);
        }

        public void Dispose()
        {
            _closed++;
        }

        internal bool Contains(uint color)
        {
            return _shown.AsSpan().Contains(color);
        }
    }
}
