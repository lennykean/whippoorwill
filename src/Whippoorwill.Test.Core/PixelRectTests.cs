using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class PixelRectTests
{
    [Test]
    public void Contains_RejectsOversizedRegionsAtNegativeCoordinates()
    {
        var bounds = new PixelRect(-20, -20, 10, 10);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(bounds.Contains(new PixelRect(-18, -18, int.MaxValue, 1)), Is.False);
        Assert.That(bounds.Contains(new PixelRect(-18, -18, 1, int.MaxValue)), Is.False);
        Assert.That(bounds.Contains(new PixelRect(-18, -18, 8, 8)), Is.True);
    }

    [Test]
    public void Contains_IncludesTheLastPixelEvenWhenTheExclusiveEdgeExceedsInt32()
    {
        var bounds = new PixelRect(int.MaxValue, int.MaxValue, 1, 1);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(bounds.Contains(bounds), Is.True);
        Assert.That(bounds.Contains(new PixelPoint(int.MaxValue, int.MaxValue)), Is.True);
    }
}
