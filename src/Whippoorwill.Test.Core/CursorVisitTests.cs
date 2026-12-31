using System.Threading;
using System.Threading.Tasks;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Windows.Overlay;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class CursorVisitTests
{
    [Test]
    public async Task WaitForStrokeAsync_ReturnsForEveryStrokeMade_AndFailsForTheRest()
    {
        using var visit = new CursorVisit();
        visit.Touch(1);
        visit.Touch(2);
        visit.Cancel();

        await visit.WaitForStrokeAsync(1, CancellationToken.None).ConfigureAwait(false);
        await visit.WaitForStrokeAsync(2, CancellationToken.None).ConfigureAwait(false);

        Assert.That(Catch(visit, 3), Is.EqualTo(ToolErrors.CursorUnavailable));
    }

    [Test]
    public void WaitForStrokeAsync_GivesUp_WhenTheBirdDoesNotCome()
    {
        using var visit = new CursorVisit(landingTimeoutMs: 1);

        Assert.That(Catch(visit, 1), Is.EqualTo(ToolErrors.CursorUnavailable));
    }

    [Test]
    public void Dispose_EndsTheVisitOnce()
    {
        var ends = 0;
        var visit = new CursorVisit(onEnd: () => ends++);

        visit.Dispose();
        visit.Dispose();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(ends, Is.EqualTo(1));
        Assert.That(visit.Read().Ended, Is.True);
    }

    private static string? Catch(CursorVisit visit, int stroke)
    {
        return Assert
            .CatchAsync<ToolException>(() => visit.WaitForStrokeAsync(stroke, CancellationToken.None).AsTask())?.Error;
    }
}
