using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows.Input;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class PointerDispatcherTests
{
    private static readonly PointerTarget Target = new(FakeWin32.Window, new PixelPoint(10, 10));

    private FakeWin32 _win32 = null!;
    private IPointerDispatcher _subject = null!;

    [SetUp]
    public void SetUp()
    {
        _win32 = new FakeWin32();
        _subject = _win32.Get<IPointerDispatcher>();
    }

    [TearDown]
    public void TearDown()
    {
        _win32.Dispose();
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task ClickAsync_SendsADoubleClickOnlyOnTheSecondStroke(int count)
    {
        var expected = new[]
        {
            "Move", "Down:Right", "Up:Right", "DoubleClick:Right", "Up:Right", "Down:Right", "Up:Right"
        };

        await ClickAsync(new PointerClick(PointerButton.Right, count)).ConfigureAwait(false);

        Assert.That(_win32.Input, Is.EqualTo(expected.Take(1 + (2 * count))));
    }

    [TestCase(PointerButton.Left, PointerModifiers.None, true)]
    [TestCase(PointerButton.Left, PointerModifiers.Shift, true)]
    [TestCase(PointerButton.Right, PointerModifiers.None, false)]
    public async Task ClickAsync_ReturnsTheControlForTheNextKeys_OnlyAfterALeftClick(
        PointerButton button,
        PointerModifiers modifiers,
        bool expected)
    {
        var next = await ClickAsync(new PointerClick(button, Modifiers: modifiers)).ConfigureAwait(false);

        Assert.That(((KeyboardTarget?)next)?.Receiver, Is.EqualTo(expected ? FakeWin32.Window.Handle : null));
    }

    [Test]
    public async Task ClickAsync_SendsMouseMessagesToAWinFormsButton_WhenItIsVisibleOnAScaledDisplay()
    {
        _win32.ClassName = "WindowsForms10.Button.app.0.1";

        await ClickAsync(new PointerClick()).ConfigureAwait(false);

        Assert.That(_win32.Input, Is.EqualTo(new[] { "Move", "Down:Left", "Up:Left" }));
    }

    [Test]
    public void ClickAsync_StopsIfTheWindowComesForwardDuringTheLastLookup()
    {
        var calls = 0;
        var locator = new Mock<IControlLocator>();
        locator.Setup(x => x.Locate(Target.Window)).Returns(() =>
        {
            if (++calls == 3)
            {
                _win32.Foreground = Target.Window.Handle;
            }

            return Target.Place;
        });
        var target = Target with { Locator = locator.Object };

        var error = Catch(() => _subject.ClickAsync(target, new PointerClick(), CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.WindowChanged));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public void ClickAsync_SendsNothing_WhenCancelledDuringTheLastLookup()
    {
        var locator = new Mock<IControlLocator>();
        locator.Setup(x => x.Locate(Target.Window)).Callback(_win32.Cancellation.Cancel).Returns(Target.Place);
        var target = Target with { Locator = locator.Object };

        Assert.CatchAsync<OperationCanceledException>(() =>
            _subject.ClickAsync(target, new PointerClick(), _win32.Cancellation.Token).AsTask());
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public void ClickAsync_StopsBetweenStrokes_WhenCancelledDuringRevalidation()
    {
        var locator = new Mock<IControlLocator>();
        locator.Setup(x => x.Locate(Target.Window)).Returns(() =>
        {
            if (_win32.Input.Contains("Up:Left"))
            {
                _win32.Cancellation.Cancel();
            }

            return Target.Place;
        });
        var target = Target with { Locator = locator.Object };

        var error = Catch(() =>
            _subject.ClickAsync(target, new PointerClick(Count: 2), _win32.Cancellation.Token).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(new[] { "Move", "Down:Left", "Up:Left" }));
    }

    [Test]
    public void ClickAndScrollAsync_SendNothing_WhenTheTargetIsGoneOnArrival()
    {
        var gone = Target with { Locator = Mock.Of<IControlLocator>() };

        var click = Catch(() => _subject.ClickAsync(gone, new PointerClick(), CancellationToken.None).AsTask());
        var scroll = Catch(() => _subject.ScrollAsync(gone, 0, 3, CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(new[] { click, scroll }, Is.All.EqualTo(ToolErrors.WindowChanged));
        Assert.That(_win32.Input, Is.Empty);
    }

    [TestCase("move", ToolErrors.WindowChanged)]
    [TestCase("resize", ToolErrors.WindowChanged)]
    [TestCase("disable", ToolErrors.WindowUnavailable)]
    [TestCase("activate", ToolErrors.WindowChanged)]
    public void ClickAsync_SendsNothing_WhenTheWindowChangesWhileTheCursorFlies(string change, string expected)
    {
        _win32.Cursor.OnArrival = change switch
        {
            "move" => () => _win32.Left = 50,
            "resize" => () => _win32.Width = 300,
            "disable" => () => _win32.Enabled = false,
            _ => () => _win32.Foreground = FakeWin32.Window.Handle
        };

        var error = Catch(() => ClickAsync(new PointerClick()).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(expected));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public void ClickAndDrag_SendNothing_WhenAnotherWindowOfTheBrowserIsInFront()
    {
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";
        _win32.Foreground = 300;

        var click = Catch(() => ClickAsync(new PointerClick()).AsTask());
        var drag = Catch(() => DragAsync());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(new[] { click, drag }, Is.All.EqualTo(ToolErrors.WindowUnavailable));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public async Task HoverAndScroll_StillWork_WhenAnotherWindowOfTheBrowserIsInFront()
    {
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";
        _win32.Foreground = 300;

        await _subject.HoverAsync(Target, CancellationToken.None).ConfigureAwait(false);
        await _subject.ScrollAsync(Target, 0, 1, CancellationToken.None).ConfigureAwait(false);

        Assert.That(_win32.Input, Is.EqualTo(new[] { "Move", "Move", "Wheel" }));
    }

    [Test]
    public async Task ClickAsync_ChecksTheForegroundAgain_AfterWaitingOutADoubleClick()
    {
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";
        await ClickAsync(new PointerClick()).ConfigureAwait(false);
        _win32.Input.Clear();
        _win32.OnDelay = () => _win32.Foreground = 300;

        var error = Catch(() => ClickAsync(new PointerClick()).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.WindowUnavailable));
        Assert.That(_win32.Input, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ClickAsync_StopsAfterTheMove_WhenABrowserWindowComesForward(bool sibling)
    {
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";
        var front = sibling ? 300 : Target.Window.Handle;
        Mock.Get(_win32.Get<IWin32Platform>())
            .Setup(x => x.GetForegroundWindow())
            .Returns(() => _win32.Input.Count == 0 ? _win32.Foreground : front);

        var error = Catch(() => ClickAsync(new PointerClick(PointerButton.Right)).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(new[] { "Move" }));
    }

    [Test]
    public void DragAsync_Releases_WhenTheUserSwitchesToAnotherWindowOfTheBrowser()
    {
        _win32.ClassName = "Chrome_WidgetWin_1";
        _win32.OnDelay = () =>
        {
            if (_win32.Input.Contains("Down:Left"))
            {
                _win32.Foreground = 300;
            }
        };

        var error = Catch(() => DragAsync());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(new[] { "Move", "Down:Left", "Up:Left" }));
    }

    [TestCase(0, ToolErrors.InputRejected)]
    [TestCase(1, ToolErrors.PartialInput)]
    [TestCase(2, ToolErrors.PartialInput)]
    public void ClickAsync_TellsWhetherAnythingArrived_WhenTheApplicationRefusesAMessage(int accepted, string expected)
    {
        _win32.AcceptedMessages = accepted;

        var error = Catch(() => ClickAsync(new PointerClick()).AsTask());

        Assert.That(error, Is.EqualTo(expected));
    }

    [Test]
    public void DragAsync_StopsAndReleases_WhenTheTargetGainsFocus()
    {
        _win32.OnDelay = () =>
        {
            if (_win32.Input.Contains("Down:Left"))
            {
                _win32.Foreground = FakeWin32.Window.Handle;
            }
        };

        var error = Catch(() => DragAsync());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(new[] { "Move", "Down:Left", "Up:Left" }));
    }

    [Test]
    public void DragAsync_ReleasesTheButton_WhenCancelledRightAfterThePress()
    {
        _win32.OnDelay = () =>
        {
            if (_win32.Input.Contains("Down:Left"))
            {
                _win32.Cancellation.Cancel();
            }
        };

        var error = Catch(() => DragAsync());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(new[] { "Move", "Down:Left", "Up:Left" }));
    }

    [Test]
    public async Task DragAsync_PullsInSteps_AndReleasesAtTheEnd()
    {
        await DragAsync().ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_win32.Input[..2], Is.EqualTo(new[] { "Move", "Down:Left" }));
        Assert.That(_win32.Input[2..^1], Has.Count.EqualTo(5).And.All.EqualTo("Drag"));
        Assert.That(_win32.Input[^1], Is.EqualTo("Up:Left"));
    }

    [Test]
    public void DragAsync_SendsNothing_WhenTheOtherEndIsGoneOnArrival()
    {
        var gone = new PointerTarget(FakeWin32.Window, new PixelRect(120, 10, 5, 5), Mock.Of<IControlLocator>());

        var error = Catch(() => DragAsync(gone));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.WindowChanged));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public void ClickAsync_RejectsAPopupThatAppearedDuringFlight()
    {
        _win32.Cursor.OnArrival = () => _win32.Popup = 300;

        var error = Catch(() => ClickAsync(new PointerClick()).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.Covered));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public void ClickAsync_RejectsANewChildAtTheSamePoint()
    {
        _win32.Cursor.OnArrival = () => _win32.Child = 400;

        var error = Catch(() => ClickAsync(new PointerClick()).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.WindowChanged));
        Assert.That(_win32.Input, Is.Empty);
    }

    [Test]
    public void ClickAsync_NamesTheOpenMenu_WhenItCoversThePlace()
    {
        _win32.Popup = 300;

        var error = Assert.CatchAsync<ToolException>(() => ClickAsync(new PointerClick()).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error?.Error, Is.EqualTo(ToolErrors.Covered));
        Assert.That(error?.Detail, Does.EndWith("use window 300 at 10,10."));
        Assert.That(_win32.Input, Is.Empty);
    }

    [TestCase("Edit", true)]
    [TestCase("DemoClass", false)]
    public async Task ClickAsync_SelectsEverythingInAnEditControl_OnTheThirdClick(string className, bool expected)
    {
        _win32.ClassName = className;

        await ClickAsync(new PointerClick(Count: 3)).ConfigureAwait(false);

        Assert.That(_win32.Input[^1], Is.EqualTo(expected ? "SelectAll" : "Up:Left"));
    }

    [Test]
    public void ClickAsync_RejectsAStaleFullSelection_WhenPostingSelectAllFails()
    {
        _win32.ClassName = "Edit";
        _win32.IsAllSelected = true;
        var platform = Mock.Get(_win32.Get<IWin32Platform>());
        platform.Setup(x => x.PostSelectAllEdit(It.IsAny<nint>())).Returns(false);

        var error = Catch(() => ClickAsync(new PointerClick(Count: 3)).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        platform.Verify(x => x.PostSelectAllEdit(It.IsAny<nint>()), Times.Once);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ClickAsync_ReturnsPartialInput_WhenAnEditControlDoesNotSelectItsText(bool isAnswering)
    {
        (_win32.ClassName, _win32.IsAnswering, _win32.IsAllSelected) = ("Edit", isAnswering, false);
        var clock = _win32.Get<TimeProvider>();
        var started = clock.GetTimestamp();

        var error = Catch(() => ClickAsync(new PointerClick(Count: 3)).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(clock.GetElapsedTime(started), Is.LessThan(TimeSpan.FromSeconds(2)));
    }

    [Test]
    public void ClickAsync_ReturnsPartialInput_WhenCancelledBeforeTheTextIsSelected()
    {
        (_win32.ClassName, _win32.IsAllSelected) = ("Edit", false);
        _win32.OnDelay = () =>
        {
            if (_win32.Input.Contains("SelectAll"))
            {
                _win32.Cancellation.Cancel();
            }
        };

        var error = Catch(() =>
            _subject.ClickAsync(Target, new PointerClick(Count: 3), _win32.Cancellation.Token).AsTask());

        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
    }

    [TestCase("Chrome_RenderWidgetHostHWND", 0, true)]
    [TestCase("Chrome_RenderWidgetHostHWND", 1, true)]
    [TestCase("Chrome_RenderWidgetHostHWND", 20, false)]
    [TestCase("DemoClass", 0, false)]
    public async Task ClickAsync_KeepsSeparateClicksApart_WhereTheProgramCountsThem(
        string className,
        int distance,
        bool expected)
    {
        _win32.ClassName = className;
        await ClickAsync(new PointerClick()).ConfigureAwait(false);
        var first = _win32.LastInputAt;
        var beside = new PointerTarget(
            Target.Window, new PixelPoint(Target.Point.X + distance, Target.Point.Y));
        await _subject.ClickAsync(beside, new PointerClick(), CancellationToken.None).ConfigureAwait(false);

        var interval = _win32.Get<TimeProvider>().GetElapsedTime(first, _win32.LastInputAt);
        Assert.That(interval >= _win32.Get<IWin32Platform>().GetDoubleClickTime(), Is.EqualTo(expected));
    }

    [Test]
    public async Task ClickAsync_KeepsSeparateClicksApart_InDifferentWindowsOfABrowser()
    {
        _win32.ClassName = "Chrome_RenderWidgetHostHWND";
        _win32.Child = 101;
        await ClickAsync(new PointerClick()).ConfigureAwait(false);
        var first = _win32.LastInputAt;

        _win32.Child = 102;
        await ClickAsync(new PointerClick()).ConfigureAwait(false);

        var interval = _win32.Get<TimeProvider>().GetElapsedTime(first, _win32.LastInputAt);
        Assert.That(interval, Is.GreaterThanOrEqualTo(_win32.Get<IWin32Platform>().GetDoubleClickTime()));
    }

    [Test]
    public async Task ClickAsync_FollowsAControl_ThatMovedDuringTheFlight()
    {
        var moved = new PixelRect(40, 40, 10, 10);
        var locator = Mock.Of<IControlLocator>(x => x.Locate(It.IsAny<WindowInfo>()) == moved);
        var target = new PointerTarget(FakeWin32.Window, new PixelRect(0, 0, 10, 10), locator);
        var flights = 0;
        _win32.Cursor.OnArrival = () => flights++;

        await _subject.ClickAsync(target, new PointerClick(), CancellationToken.None).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(flights, Is.EqualTo(2));
        Assert.That(_win32.Input, Has.Count.EqualTo(3));
    }

    [Test]
    public async Task ClickAsync_ClicksTwice_WhenTheControlTakesNoDoubleClicks()
    {
        _win32.TakesDoubleClicks = false;

        await ClickAsync(new PointerClick(Count: 2)).ConfigureAwait(false);

        Assert.That(
            _win32.Input, Is.EqualTo(new[] { "Move", "Down:Left", "Up:Left", "Down:Left", "Up:Left" }));
    }

    [Test]
    public void ScrollAsync_ReturnsPartialInput_WhenCancelledBetweenTicks()
    {
        _win32.OnDelay = () =>
        {
            if (_win32.Input.Contains("Wheel"))
            {
                _win32.Cancellation.Cancel();
            }
        };

        var error = Catch(() => _subject.ScrollAsync(Target, 0, 3, _win32.Cancellation.Token).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(_win32.Input, Is.EqualTo(new[] { "Move", "Wheel" }));
    }

    private static string? Catch(Func<Task> act)
    {
        return Assert.CatchAsync<ToolException>(() => act())?.Error;
    }

    private ValueTask<TextTarget?> ClickAsync(PointerClick click)
    {
        return _subject.ClickAsync(Target, click, CancellationToken.None);
    }

    private Task DragAsync(PointerTarget to)
    {
        return _subject.DragAsync(Target, to, 100, _win32.Cancellation.Token).AsTask();
    }

    private Task DragAsync()
    {
        return DragAsync(new PointerTarget(FakeWin32.Window, new PixelPoint(120, 10)));
    }
}
