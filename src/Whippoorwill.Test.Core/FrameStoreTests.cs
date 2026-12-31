using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class FrameStoreTests
{
    private static readonly WindowInfo Window = CreateWindow(100);
    private static readonly RegionView View = new(new PixelRect(0, 0, 400, 300), 4, 1);

    private readonly SessionContext _sessions = new();
    private readonly InstantClock _time = new(() => { });
    private InputGate _inputs = null!;
    private FrameStore _subject = null!;

    [SetUp]
    public void SetUp()
    {
        _inputs = new InputGate(Mock.Of<IWindowCatalog>(), new FakeInputShare(), _sessions);
        _subject = new FrameStore(_sessions, new NullTraceSink(), _time);
    }

    [TearDown]
    public void TearDown()
    {
        _subject.Dispose();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DropUnusedPictures_KeepsTheLook_AndPicturesThatAreStillInUse(bool used)
    {
        var image = new WindowImage(1, 1, new byte[4]);
        var frame = _subject.Store(Window, [CreateControl(1)], image, 0);
        var id = _subject.AddPicture(frame, View);
        await Task.Delay(FrameStore.PictureLifetime / 2, _time).ConfigureAwait(false);
        if (used)
        {
            _subject.FindPicture(id);
        }

        await Task.Delay(FrameStore.PictureLifetime / 2, _time).ConfigureAwait(false);
        _subject.DropUnusedPictures();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_subject.FindPicture(id) is not null, Is.EqualTo(used));
        Assert.That(frame.HasPixels, Is.EqualTo(used));
        Assert.That(FindLeft(), Is.EqualTo(1));
    }

    [Test]
    public async Task DropUnusedPictures_KeepsWhatWasSeen_WhileAnAgentWaitsForAChange()
    {
        var image = new WindowImage(Window.Width, Window.Height, new byte[Window.Width * Window.Height * 4]);
        _subject.Store(Window, [CreateControl(1)], image, 0);

        for (var wait = 1; wait <= 3; wait++)
        {
            await Task.Delay(FrameStore.PictureLifetime / 2, _time).ConfigureAwait(false);
            _subject.DropUnusedPictures();
            Assert.That(_subject.GetLastSeen(Window), Is.SameAs(image), $"wait {wait}");
        }
    }

    [Test]
    public void Store_DropsTheOldestWindow_WhenItIsFull()
    {
        var windows = Enumerable.Range(1, FrameStore.MaxFrames + 1).Select(CreateWindow).ToList();

        windows.ForEach(window => _subject.Store(window, [CreateControl(1)], null, 0));

        Assert.That(windows.FindAll(window => _subject.FindLook(window) is null), Is.EqualTo(windows[..1]));
    }

    [Test]
    public void AddPicture_DropsTheOldestOne_WhenTheFrameIsFull()
    {
        var frame = _subject.Store(Window, [], null, _inputs.Count(Window.Handle));

        var ids = Enumerable.Range(0, ObservedFrame.MaxPictures + 1)
            .Select(_ => _subject.AddPicture(frame, View))
            .ToList();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(ids, Is.Unique);
        Assert.That(ids.FindAll(id => _subject.FindPicture(id) is null), Is.EqualTo(ids[..1]));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Picture_StaysUsableInItsBatch_UntilAnotherOneSendsInput(bool interrupted)
    {
        var frame = _subject.Store(Window, [], null, _inputs.Count(Window.Handle));
        using var batch = _subject.EnterBatch([]);
        await SendAsync().ConfigureAwait(false);
        await SendAsync().ConfigureAwait(false);
        var found = new List<(bool Current, bool Usable)> { Check() };

        using (_subject.EnterBatch([]))
        {
            found.Add(Check());
            if (interrupted)
            {
                await SendAsync().ConfigureAwait(false);
            }
        }

        found.Add(Check());

        Assert.That(found, Is.EqualTo(new[] { (false, true), (false, false), (false, !interrupted) }));

        (bool Current, bool Usable) Check()
        {
            return (_inputs.IsCurrent(frame), _inputs.IsUsable(frame));
        }
    }

    [Test]
    public void FindPicture_OnlySearchesTheCallingSession_EvenDuringABatch()
    {
        var frame = _subject.Store(Window, [], new WindowImage(1, 1, new byte[4]), 0);
        var picture = _subject.AddPicture(frame, View);

        using var scope = Assert.EnterMultipleScope();
        using (_sessions.Enter("other"))
        {
            Assert.That(_subject.FindPicture(picture), Is.Null);
            using var batch = _subject.EnterBatch([]);
            Assert.That(_subject.FindPicture(picture), Is.Null);
        }

        using var ownBatch = _subject.EnterBatch([]);
        _subject.Store(Window, [], null, 0);
        Assert.That(_subject.FindPicture(picture)?.Frame, Is.SameAs(frame));
    }

    [Test]
    public void FindLook_ReturnsTheLastLookOfEveryAgent()
    {
        _subject.Store(Window, [CreateControl(1)], null, _inputs.Count(Window.Handle));
        int?[] others;
        using (_sessions.Enter("other"))
        {
            var before = FindLeft();
            _subject.Store(Window, [CreateControl(2)], null, _inputs.Count(Window.Handle));
            others = [before, FindLeft()];
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(others, Is.EqualTo(new int?[] { null, 2 }));
        Assert.That(FindLeft(), Is.EqualTo(1));
        Assert.That(_subject.FindLook(Window with { ProcessId = 43 }), Is.Null);
    }

    [Test]
    public void FindLook_ReturnsTheLookFromBeforeTheBatch_WhenAStepLooksAgain()
    {
        _subject.Store(Window, [CreateControl(1)], null, _inputs.Count(Window.Handle));
        int? inside;
        using (_subject.EnterBatch([]))
        {
            _subject.Store(Window, [CreateControl(2)], null, _inputs.Count(Window.Handle));
            inside = FindLeft();
        }

        Assert.That(new[] { inside, FindLeft() }, Is.EqualTo(new int?[] { 1, 2 }));
    }

    [Test]
    public async Task Store_KeepsTheElementNumbersAndTheirAge_WhenOnlyAPictureWasTaken()
    {
        var picture = new WindowImage(1, 1, new byte[4]);
        _subject.Store(Window, [CreateControl(1)], null, _inputs.Count(Window.Handle));
        await SendAsync().ConfigureAwait(false);

        _subject.Store(Window, [], picture, _inputs.Count(Window.Handle));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(FindLeft(), Is.EqualTo(1));
        Assert.That(_subject.FindLook(Window)?.InputCount, Is.Zero);
        Assert.That(_inputs.Count(100), Is.EqualTo(1));
    }

    private static ControlInfo CreateControl(int left)
    {
        var place = new PixelRect(left, 0, 10, 10);
        return new ControlInfo(4, 0, "Button", "Save", string.Empty, true, false, place, null, null, null);
    }

    private static WindowInfo CreateWindow(int id)
    {
        return FakeDesktop.CreateWindow(id, "demo", "A", 400, 300);
    }

    private int? FindLeft()
    {
        return _subject.FindLook(Window)?.Find(4).Place?.X;
    }

    private async Task SendAsync()
    {
        await _inputs.SendAsync(Window, () => ValueTask.CompletedTask, CancellationToken.None).ConfigureAwait(false);
    }
}
