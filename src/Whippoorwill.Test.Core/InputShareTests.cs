using System;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Windows.Input;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class InputShareTests
{
    private const nint Window = 0x7FFF1234;

    private readonly string _scope = Guid.NewGuid().ToString("N");

    [Test]
    public async Task EnterAsync_LetsOneProcessInAtATime()
    {
        using var one = new InputShare(TimeSpan.FromSeconds(5), _scope);
        using var other = new InputShare(TimeSpan.FromSeconds(5), _scope);
        var first = await one.EnterAsync(Window, CancellationToken.None).ConfigureAwait(false);
        var second = other.EnterAsync(Window, CancellationToken.None).AsTask();

        await Task.Delay(50).ConfigureAwait(false);
        var enteredEarly = second.IsCompleted;
        first.Dispose();
        (await second.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false)).Dispose();

        Assert.That(enteredEarly, Is.False);
    }

    [Test]
    public void EnterAsync_CanBeCancelled()
    {
        using var subject = new InputShare(TimeSpan.FromSeconds(5), _scope);
        using var cancellation = new CancellationTokenSource(20);
        using var turn = subject.EnterAsync(Window + 1, CancellationToken.None).AsTask().Result;

        Assert.CatchAsync<OperationCanceledException>(
            () => subject.EnterAsync(Window + 1, cancellation.Token).AsTask());
    }

    [Test]
    public async Task EnterAsync_DoesNotRunTheHandler_WhenAnotherServerKeepsTheTurn()
    {
        using var first = new InputShare(TimeSpan.FromSeconds(5), _scope);
        using var second = new InputShare(TimeSpan.Zero, _scope);
        using var desktop = new FakeDesktop(second, FakeDesktop.CreateWindow((int)Window, "Demo", "Demo"));
        using var turn = await first.EnterAsync(Window, CancellationToken.None).ConfigureAwait(false);

        var result = await desktop.CallAsync("click", $$"""{"window":{{Window}},"x":1,"y":2}""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(ToolErrors.InputUnavailable));
        Assert.That(desktop.Clicks, Is.Empty);
    }

    [Test]
    public async Task Copy_WaitsForOtherServersOnlyWhenReadingASelection()
    {
        using var first = new InputShare(TimeSpan.FromSeconds(5), _scope);
        using var second = new InputShare(TimeSpan.Zero, _scope);
        using var desktop = new FakeDesktop(second, FakeDesktop.CreateWindow((int)Window, "Demo", "Demo"));
        var keyboard = Mock.Get(desktop.Get<IKeyboardDispatcher>());
        keyboard.Setup(x => x.ReadSelectionAsync(It.IsAny<TextTarget>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("selected");
        await desktop.CallAsync("click", $$"""{"window":{{Window}},"x":1,"y":2}""").ConfigureAwait(false);

        using var turn = await first.EnterAsync(Window, CancellationToken.None).ConfigureAwait(false);
        var literal = await desktop
            .CallAsync("copy", $$"""{"window":{{Window}},"text":"keep"}""")
            .ConfigureAwait(false);
        var selection = await desktop.CallAsync("copy", $$"""{"window":{{Window}}}""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(literal.Text, Is.EqualTo("copied 4 characters"));
        Assert.That(selection.Error, Is.EqualTo(ToolErrors.InputUnavailable));
        keyboard.VerifyNoOtherCalls();
    }

    [Test]
    public void Add_PreservesEveryIncrement_WhenWindowsShareACounter()
    {
        using var one = new InputShare(TimeSpan.FromSeconds(5), _scope);
        using var other = new InputShare(TimeSpan.FromSeconds(5), _scope);
        var before = one.Count(Window);
        const int iterations = 10000;

        Parallel.For(0, iterations, i => _ = i % 2 == 0 ? one.Add(Window) : other.Add(Window + 4096));

        Assert.That(one.Count(Window), Is.EqualTo(before + iterations));
    }

    [Test]
    public void Count_IncludesTheInputOfOthers()
    {
        using var one = new InputShare(TimeSpan.FromSeconds(5), _scope);
        using var other = new InputShare(TimeSpan.FromSeconds(5), _scope);
        var before = one.Count(Window);

        var added = other.Add(Window);

        Assert.That(new[] { added, one.Count(Window) }, Is.All.EqualTo(before + 1));
    }
}
