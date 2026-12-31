using System;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;
using Whippoorwill.Windows.Input;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class InputGateTests
{
    private static readonly WindowInfo Window = FakeDesktop.CreateWindow(100, "Demo", "A");

    private readonly SessionContext _sessions = new();
    private Mock<IWindowCatalog> _catalog = null!;
    private InputGate _subject = null!;

    [SetUp]
    public void SetUp()
    {
        _catalog = new Mock<IWindowCatalog>();
        _subject = new InputGate(_catalog.Object, new FakeInputShare(), _sessions);
    }

    [TestCase(ToolErrors.WindowChanged, 0, false)]
    [TestCase(ToolErrors.KeyboardTargetUnavailable, 0, false)]
    [TestCase(ToolErrors.InputRejected, 0, true)]
    [TestCase(ToolErrors.UnsupportedKey, 0, true)]
    [TestCase(ToolErrors.PartialInput, 1, false)]
    public async Task SendAsync_CountsFailedInput_OnlyIfSomeOfItMayHaveArrived(
        string error,
        int counted,
        bool keepsTarget)
    {
        await SendAsync(receiver: 7).ConfigureAwait(false);

        Assert.CatchAsync<ToolException>(() => _subject
            .SendAsync(Window, () => throw new ToolException(error), CancellationToken.None)
            .AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_subject.Count(100), Is.EqualTo(1 + counted));
        Assert.That(_subject.FindTextTarget(Window) is not null, Is.EqualTo(keepsTarget));
    }

    [Test]
    public void SendAsync_AssumesPossibleInput_WhenCancellationDidNotComeFromTheCaller()
    {
        Assert.CatchAsync<OperationCanceledException>(() => _subject
            .SendAsync(Window, () => throw new OperationCanceledException(), CancellationToken.None)
            .AsTask());

        Assert.That(_subject.Count(100), Is.EqualTo(1));
    }

    [Test]
    public async Task SendAsync_PreservesAnotherSessionsTarget_WhenCancelledBeforeDispatch()
    {
        await SendAsync(receiver: 7).ConfigureAwait(false);
        using var stop = new CancellationTokenSource();
        using (_sessions.Enter("other"))
        {
            Assert.CatchAsync<OperationCanceledException>(() => _subject.SendAsync(Window, async () =>
            {
                await stop.CancelAsync().ConfigureAwait(false);
                stop.Token.ThrowIfCancellationRequested();
            },
            stop.Token).AsTask());
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_subject.Count(Window.Handle), Is.EqualTo(1));
        Assert.That(_subject.FindTextTarget(Window), Is.Not.Null);
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task SendAsync_WantsANewClick_WhenTheWindowCameToTheFront(bool cameToFront, bool expected)
    {
        _catalog.Setup(x => x.ComesToFrontAsync(Window, CancellationToken.None)).ReturnsAsync(cameToFront);

        var reported = await SendAsync(receiver: 7).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(reported, Is.EqualTo(cameToFront));
        Assert.That(_subject.FindTextTarget(Window) is not null, Is.EqualTo(expected));
    }

    [Test]
    public async Task FindTextTarget_ReturnsItOnlyToTheLastSessionThatClicked()
    {
        using var first = _sessions.Enter("first");
        await SendAsync(receiver: 1).ConfigureAwait(false);
        nint?[] second;
        using (_sessions.Enter("second"))
        {
            var before = ((KeyboardTarget?)_subject.FindTextTarget(Window))?.Receiver;
            await SendAsync(receiver: 2).ConfigureAwait(false);
            second = [before, ((KeyboardTarget?)_subject.FindTextTarget(Window))?.Receiver];
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(second, Is.EqualTo(new nint?[] { null, 2 }));
        Assert.That(_subject.FindTextTarget(Window), Is.Null);
    }

    [Test]
    public async Task ForgetTextTarget_LeavesAnotherSessionsFieldAloneUntilInputArrives()
    {
        await SendAsync(receiver: 7).ConfigureAwait(false);
        using (_sessions.Enter("other"))
        {
            _subject.ForgetTextTarget(Window);
        }

        Assert.That(_subject.FindTextTarget(Window), Is.Not.Null);
        using (_sessions.Enter("other"))
        {
            await SendAsync(receiver: 0).ConfigureAwait(false);
        }

        Assert.That(_subject.FindTextTarget(Window), Is.Null);
    }

    [Test]
    public async Task FindTextTarget_SurvivesANewTitle_ButNotAnotherProcessOrSize()
    {
        await SendAsync(receiver: 7).ConfigureAwait(false);
        var renamed = Window with { Title = "*A", Foreground = true };

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_subject.FindTextTarget(renamed)?.Window, Is.EqualTo(renamed));
        Assert.That(_subject.FindTextTarget(renamed with { ProcessId = 43 }), Is.Null);
        Assert.That(_subject.FindTextTarget(renamed with { Width = 401 }), Is.Null);
    }

    [Test]
    public void SendAsync_SaysThatTheWindowCameToTheFront_EvenIfTheInputStopped()
    {
        _catalog
            .Setup(x => x.ComesToFrontAsync(It.IsAny<WindowInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var error = Assert.CatchAsync<ToolException>(() => _subject.SendAsync(
            new PointerTarget(Window, default(PixelPoint)),
            () => throw new ToolException(ToolErrors.PartialInput, "It stopped."),
            CancellationToken.None).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error?.Error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(error?.Detail, Is.EqualTo("It stopped. The window came to the front."));
        Assert.That(_subject.Count(Window.Handle), Is.EqualTo(1));
    }

    private ValueTask<bool> SendAsync(nint receiver)
    {
        var target = new PointerTarget(Window, default(PixelPoint));
        TextTarget? next = receiver == 0 ? null : new KeyboardTarget(target, receiver);
        return _subject.SendAsync(target, () => ValueTask.FromResult(next), CancellationToken.None);
    }
}
