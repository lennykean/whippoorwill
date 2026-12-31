using System;

using Microsoft.Extensions.Options;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core.Tools;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class RegionViewServiceTests
{
    [Test]
    public void CreateView_WideShortStripWithGrid_AutoScalesToReadableCells()
    {
        var service = CreateService();
        var bounds = new PixelRect(0, 0, 950, 115);

        var view = service.CreateView(bounds, grid: 10, explicitScale: null);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(view.Scale, Is.EqualTo(2));
        Assert.That(view.ContentWidth, Is.EqualTo(1900));
        Assert.That(view.ContentHeight, Is.EqualTo(230));
        Assert.That(view.EnsureReadable, Throws.Nothing);
    }

    [Test]
    public void CreateView_WideShortStripWithExplicitScale_HonorsExplicitScaleAndFailsValidation()
    {
        var service = CreateService();
        var bounds = new PixelRect(0, 0, 950, 115);

        var view = service.CreateView(bounds, grid: 10, explicitScale: 1);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(view.Scale, Is.EqualTo(1));
        Assert.That(view.EnsureReadable, Throws.TypeOf<ToolException>());
    }

    [Test]
    public void CreateView_NormalCropWithGrid_UsesComputeAutoScale()
    {
        var service = CreateService();
        var bounds = new PixelRect(100, 100, 300, 300);

        var view = service.CreateView(bounds, grid: 6, explicitScale: null);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(view.Scale, Is.EqualTo(4));
        Assert.That(view.EnsureReadable, Throws.Nothing);
    }

    [Test]
    public void CreateView_ExtremeStripExceedingMaxAutoScaleDimension_DoesNotBlowUpAndFailsGridTooDense()
    {
        var unCappedService = CreateService(new WhippoorwillOptions { MaxImageDimension = null });
        var defaultService = CreateService();
        var wideStrip = new PixelRect(0, 0, 2500, 20);
        var midStrip = new PixelRect(0, 0, 1500, 20);

        var uncappedWideView = unCappedService.CreateView(wideStrip, grid: 10, explicitScale: null);
        var defaultWideView = defaultService.CreateView(wideStrip, grid: 10, explicitScale: null);
        var defaultMidView = defaultService.CreateView(midStrip, grid: 10, explicitScale: null);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(uncappedWideView.Scale, Is.EqualTo(1));
        Assert.That(Math.Max(uncappedWideView.OutputWidth, uncappedWideView.OutputHeight), Is.LessThanOrEqualTo(4096));
        Assert.That(uncappedWideView.EnsureReadable, Throws.TypeOf<ToolException>());

        Assert.That(Math.Max(defaultWideView.OutputWidth, defaultWideView.OutputHeight), Is.LessThanOrEqualTo(4096));
        Assert.That(defaultWideView.EnsureReadable, Throws.TypeOf<ToolException>());

        Assert.That(defaultMidView.Scale, Is.EqualTo(1));
        Assert.That(Math.Max(defaultMidView.OutputWidth, defaultMidView.OutputHeight), Is.LessThanOrEqualTo(4096));
        Assert.That(defaultMidView.EnsureReadable, Throws.TypeOf<ToolException>());
    }

    [Test]
    public void CreateOverviewView_KeepsCellsReadable_WhenTheWindowIsWideAndShort()
    {
        var service = CreateService(new WhippoorwillOptions { MaxImageDimension = 1536 });
        var bounds = new PixelRect(0, 0, 2560, 260);

        var view = service.CreateView(bounds, grid: 10, explicitScale: null);
        var overview = service.CreateOverviewView(bounds, grid: 10);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(view.EnsureReadable, Throws.Nothing);
        Assert.That(view.ContentHeight, Is.GreaterThanOrEqualTo(200));
        Assert.That(view.Scale, Is.EqualTo(200 / 260.0));
        Assert.That(overview, Is.EqualTo(view));
    }

    [Test]
    public void CreateOverviewView_MapsClicksOnTheDownscaledImageToTheWindow()
    {
        var bounds = new PixelRect(0, 0, 2560, 1400);
        var view = CreateService().CreateOverviewView(bounds, grid: 10);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(view.Scale, Is.EqualTo(0.6));
        Assert.That(view.OutputWidth, Is.EqualTo(1536 + 28));
        Assert.That(view.OutputHeight, Is.EqualTo(840 + 28));
        Assert.That(view.EnsureReadable, Throws.Nothing);
        Assert.That(view.ResolveTarget(null, 28 + 768, 28 + 420), Is.EqualTo(new PixelPoint(1280, 700)));
        Assert.That(view.ResolveTarget("E5", null, null), Is.EqualTo(new PixelPoint(1152, 630)));
    }

    [Test]
    public void CreateOverviewView_KeepsTheFullSize_WhenThereIsNoCap()
    {
        var service = CreateService(new WhippoorwillOptions { MaxImageDimension = null });
        var view = service.CreateOverviewView(new PixelRect(0, 0, 2560, 1400), grid: 0);

        Assert.That((view.Scale, view.OutputWidth, view.OutputHeight), Is.EqualTo((1.0, 2560, 1400)));
    }

    private static RegionViewService CreateService(WhippoorwillOptions? options = null)
    {
        return new RegionViewService(Options.Create(options ?? new WhippoorwillOptions()));
    }
}
