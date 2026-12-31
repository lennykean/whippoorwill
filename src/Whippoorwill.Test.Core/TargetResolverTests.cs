using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;
using Whippoorwill.Core.Tools;
using Whippoorwill.Windows.Input;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class TargetResolverTests
{
    private static readonly WindowInfo Window = FakeDesktop.CreateWindow(10, "Demo", "Demo", 100, 100);
    private static readonly PixelRect Place = new(10, 10, 20, 20);
    private static readonly PixelRect Moved = new(50, 50, 20, 20);
    private static readonly PlaceRequest Control = new() { Window = 10, ElementIndex = 4 };

    private Mock<IControlLocator> _locator = null!;
    private InputGate _inputs = null!;
    private FrameStore _frames = null!;
    private TargetResolver _subject = null!;

    [SetUp]
    public void SetUp()
    {
        var sessions = new SessionContext();
        _locator = new Mock<IControlLocator>();
        _inputs = new InputGate(Mock.Of<IWindowCatalog>(), new FakeInputShare(), sessions);
        _frames = new FrameStore(sessions, new NullTraceSink(), new InstantClock(() => { }));
        var catalog = Mock.Of<IWindowCatalog>(x => x.Find(Window.Handle) == Window && x.IsEnabled(Window.Handle));
        _subject = new TargetResolver(new WindowResolver(catalog, new NullTraceSink()), _frames, _inputs);
    }

    [TearDown]
    public void TearDown()
    {
        _frames.Dispose();
    }

    [Test]
    public async Task Resolve_UsesAPlaceOnlyUntilTheNextInput()
    {
        await LookAsync(locator: null, input: false).ConfigureAwait(false);
        var before = _subject.Resolve(Control).Place;
        await LookAsync(locator: null, input: true).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(before, Is.EqualTo(Place));
        Assert.That(Catch(), Is.EqualTo(ToolErrors.ObservationRequired));
    }

    [Test]
    public void Resolve_RefusesAPlace_WhenTheWindowIsNotAsTheAgentSawIt()
    {
        _frames.Store(Window with { Left = 5 }, [CreateControl(null)], null, 0);

        Assert.That(Catch(), Is.EqualTo(ToolErrors.WindowChanged));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Resolve_FindsTheElementAgain_WhenItCanBeToldApart(bool input)
    {
        await LookAsync(_locator.Object, input).ConfigureAwait(false);
        _locator.Setup(x => x.Locate(Window)).Returns(Moved);

        Assert.That(_subject.Resolve(Control).Place, Is.EqualTo(Moved));
    }

    [Test]
    public async Task Resolve_ReturnsACheckThatFails_WhenTheElementMovesOrGoes()
    {
        await LookAsync(_locator.Object, input: false).ConfigureAwait(false);
        _locator.SetupSequence(x => x.Locate(Window))
            .Returns(Moved)
            .Returns(Moved)
            .Returns(Place)
            .Returns((PixelRect?)null);

        var target = _subject.Resolve(Control);

        Assert.That(
            new[] { target.IsStillThere(), target.IsStillThere(), target.IsStillThere() },
            Is.EqualTo(new[] { true, false, false }));
    }

    [Test]
    public void Resolve_ForgetsWhereTheAgentTyped_EvenIfTheNewPlaceIsWrong()
    {
        _inputs.RememberTextTarget(new KeyboardTarget(new PointerTarget(Window, default(PixelPoint)), 7));

        Assert.Catch<ToolException>(() => _subject.Resolve(new PlaceRequest { Window = 10, X = 500, Y = 5 }));

        Assert.That(_inputs.FindTextTarget(Window), Is.Null);
    }

    private static ControlInfo CreateControl(IControlLocator? locator)
    {
        return new ControlInfo(4, 0, "Button", "Save", string.Empty, true, false, Place, null, null, locator);
    }

    private string? Catch()
    {
        return Assert.Catch<ToolException>(() => _subject.Resolve(Control))?.Error;
    }

    private async Task LookAsync(IControlLocator? locator, bool input)
    {
        _frames.Store(Window, [CreateControl(locator)], null, _inputs.Count(Window.Handle));
        if (input)
        {
            await _inputs
                .SendAsync(Window, () => ValueTask.CompletedTask, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }
}
