using System;

using NUnit.Framework;

using SkiaSharp;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class RegionRendererTests
{
    [Test]
    public void Render_KeepsEveryPixel_WhenNotScaled()
    {
        var image = CreateNoise(64, 48);

        using var rendered = Decode(image, new RegionView(new PixelRect(0, 0, 64, 48), Grid: 0, Scale: 1));

        Assert.That(rendered.GetPixelSpan().SequenceEqual(image.Pixels), Is.True);
    }

    [Test]
    public void Render_MagnifiesTheRegionBehindTheMargin_WhenGridded()
    {
        var image = CreateNoise(64, 48);
        var view = new RegionView(new PixelRect(8, 4, 20, 10), Grid: 2, Scale: 10);

        using var rendered = Decode(image, view);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(rendered.Info.Size, Is.EqualTo(new SKSizeI(228, 128)));
        Assert.That(rendered.GetPixel(28 + 5, 28 + 5), Is.EqualTo(ReadPixel(image, 8, 4)));
        Assert.That(rendered.GetPixel(28 + 195, 28 + 95), Is.EqualTo(ReadPixel(image, 27, 13)));
        Assert.That(rendered.GetPixel(28 + 100, 28 + 5), Is.Not.EqualTo(ReadPixel(image, 18, 4)), "grid line");
    }

    private static WindowImage CreateNoise(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        new Random(1).NextBytes(pixels);
        for (var i = 3; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
        }

        return new WindowImage(width, height, pixels);
    }

    private static SKColor ReadPixel(WindowImage image, int x, int y)
    {
        var pixel = image.Pixels.AsSpan(((y * image.Width) + x) * 4, 4);
        return new SKColor(pixel[2], pixel[1], pixel[0]);
    }

    private static SKBitmap Decode(WindowImage image, RegionView view)
    {
        var info = new SKImageInfo(view.OutputWidth, view.OutputHeight, SKColorType.Bgra8888, SKAlphaType.Opaque);
        return SKBitmap.Decode(RegionRenderer.Render(image, view), info);
    }
}
