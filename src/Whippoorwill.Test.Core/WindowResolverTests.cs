using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class WindowResolverTests
{
    [TestCase(true, ToolErrors.WindowChanged)]
    [TestCase(false, null)]
    public void ResolveForInput_RefusesAWindowThatCameToTheFrontDuringTheBatch_OnlyIfAsked(bool stop, string? expected)
    {
        var background = FakeDesktop.CreateWindow(10, "Demo", "Demo");
        var front = FakeDesktop.CreateWindow(20, "Other", "Other") with { Foreground = true };
        using var desktop = new FakeDesktop(background, front);
        using var batch = desktop.Get<FrameStore>().EnterBatch(desktop.Windows, stop);
        var before = new[] { Resolve(desktop, background), Resolve(desktop, front) };

        desktop.Windows[0] = background with { Foreground = true };

        using var scope = Assert.EnterMultipleScope();
        Assert.That(before, Is.All.Null);
        Assert.That(Resolve(desktop, background), Is.EqualTo(expected));
        Assert.That(batch.ForegroundChanged, Is.True);
    }

    [Test]
    public void ResolveForInput_SaysWhatToDo_WhenTheWindowIsMinimized()
    {
        using var desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "Demo", "Demo") with { Minimized = true });

        var error = Assert.Catch<ToolException>(() => desktop.Get<WindowResolver>()
            .ResolveForInput(10));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error?.Error, Is.EqualTo(ToolErrors.WindowUnavailable));
        Assert.That(error?.Detail, Does.Contain("manage_window"));
    }

    private static string? Resolve(FakeDesktop desktop, WindowInfo window)
    {
        try
        {
            desktop.Get<WindowResolver>().ResolveForInput(window.Handle);
            return null;
        }
        catch (ToolException e)
        {
            return e.Error;
        }
    }
}
