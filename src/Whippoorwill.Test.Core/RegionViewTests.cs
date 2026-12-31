using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class RegionViewTests
{
    [Test]
    public void ResolveTarget_MapsCellsAndPixelsToTheWindow()
    {
        var subject = new RegionView(new PixelRect(10, 20, 100, 100), Grid: 5, Scale: 2);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(subject.EnsureReadable, Throws.Nothing);
        Assert.That(subject.Select("B2:C3"), Is.EqualTo(new PixelRect(30, 40, 40, 40)));
        Assert.That(subject.Select("C3:A1"), Is.Null);
        Assert.That(subject.ResolveTarget("A1", null, null), Is.EqualTo(new PixelPoint(20, 30)));
        Assert.That(subject.ResolveTarget(null, 27, 40), Is.Null);
        Assert.That(subject.ResolveTarget(null, 28, 28), Is.EqualTo(new PixelPoint(10, 20)));
    }

    [Test]
    public void EnsureReadable_WantsAtLeastOneOriginalPixelPerCell()
    {
        var subject = new RegionView(new PixelRect(0, 0, 4, 4), Grid: 4, Scale: 64);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(subject.EnsureReadable, Throws.Nothing);
        Assert.That((subject with { Grid = 10 }).EnsureReadable, Throws.TypeOf<ToolException>());
    }

    [TestCase(28, 28, 20, 20, 10, 20, 10, 10)]
    [TestCase(29, 29, 1, 1, 10, 20, 1, 1)]
    [TestCase(47, 28, 3, 200, 19, 20, 2, 100)]
    public void ResolveRegion_FindsEveryPixelThatIsTouched(
        int x, int y, int width, int height, int left, int top, int expectedWidth, int expectedHeight)
    {
        var subject = new RegionView(new PixelRect(10, 20, 100, 100), Grid: 5, Scale: 2);

        Assert.That(
            subject.ResolveRegion(new PixelRect(x, y, width, height)),
            Is.EqualTo(new PixelRect(left, top, expectedWidth, expectedHeight)));
    }

    [TestCase(27, 28, 5, 5)]
    [TestCase(28, 28, 201, 5)]
    [TestCase(28, 28, 0, 5)]
    [TestCase(int.MaxValue, 28, int.MaxValue, 5)]
    public void ResolveRegion_ReturnsNull_WhenItIsNotInsideThePicture(int x, int y, int width, int height)
    {
        var subject = new RegionView(new PixelRect(10, 20, 100, 100), Grid: 5, Scale: 2);

        Assert.That(subject.ResolveRegion(new PixelRect(x, y, width, height)), Is.Null);
    }

    [TestCase(5, 100)]
    [TestCase(100, 5)]
    public void Select_ReturnsNull_WhenACellHasNoPixels(int width, int height)
    {
        var subject = new RegionView(new PixelRect(0, 0, width, height), Grid: 10, Scale: 40);

        Assert.That(subject.Select("A1"), Is.Null);
    }
}
