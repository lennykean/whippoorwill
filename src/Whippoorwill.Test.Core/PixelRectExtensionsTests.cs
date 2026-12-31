using System.Linq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Windows;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class PixelRectExtensionsTests
{
    private static readonly PixelRect Target = new(10, 10, 100, 100);

    [TestCase(false)]
    [TestCase(false, 0, 0, 50, 200)]
    [TestCase(false, 0, 0, 109, 200)]
    [TestCase(false, 20, 20, 50, 50)]
    [TestCase(true, 10, 10, 100, 100)]
    [TestCase(true, 0, 0, 50, 200, 50, 0, 200, 200)]
    [TestCase(false, 0, 0, 50, 200, 51, 0, 200, 200)]
    [TestCase(true, 0, 0, 200, 60, 0, 60, 60, 200, 60, 60, 60, 60)]
    public void Cover_IsTrue_OnlyWhenNothingStaysOpen(bool expected, params int[] sides)
    {
        var covers = sides.Chunk(4).Select(side => new PixelRect(side[0], side[1], side[2], side[3]));

        Assert.That(covers.Cover(Target), Is.EqualTo(expected));
    }
}
