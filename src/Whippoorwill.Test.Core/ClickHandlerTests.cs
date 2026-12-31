using System;
using System.Linq;
using System.Threading.Tasks;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class ClickHandlerTests
{
    private static readonly PixelRect Place = new(4, 2, 10, 4);

    private FakeDesktop _desktop = null!;
    private string _seen = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "Demo", "Demo"));
    }

    [TearDown]
    public void TearDown()
    {
        _desktop.Dispose();
    }

    [Test]
    public async Task Click_IsAPlainLeftClick_UnlessTheAgentSaysMore()
    {
        await ClickAsync("""{"window":10,"x":4,"y":3}""").ConfigureAwait(false);
        await ClickAsync(
            """
            {"window":10,"x":4,"y":3,"mouse_button":"middle","click_count":2,"click_interval_ms":80,
             "modifiers":["ctrl","shift"],"barrel_rolls":3}
            """).ConfigureAwait(false);

        Assert.That(_desktop.Clicks.Select(click => click.Click), Is.EqualTo(new[]
        {
            new PointerClick(),
            new PointerClick(PointerButton.Middle, 2, 80, PointerModifiers.Control | PointerModifiers.Shift, 3)
        }));
    }

    /// <summary>The test screenshot uses half scale with 28-pixel margins for grid labels.</summary>
    [TestCase("""{"window":10,"element_index":4}""", 9, 4)]
    [TestCase("""{"window":10,"element_index":4,"x":1,"y":1}""", 9, 4)]
    [TestCase("""{"window":10,"x":12.9,"y":3}""", 12, 3)]
    [TestCase("""{"screenshot_id":"seen","x":28,"y":28}""", 0, 0)]
    [TestCase("""{"screenshot_id":"seen","x":38,"y":30}""", 20, 4)]
    [TestCase("""{"window":10,"screenshot_id":"seen","cell":"b1"}""", 22, 2)]
    [TestCase("""{"screenshot_id":"seen","element_index":4}""", 9, 4)]
    public async Task Click_FindsThePlace(string arguments, int x, int y)
    {
        Observe();

        var result = await ClickAsync(arguments).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Is.EqualTo("sent"));
        Assert.That(_desktop.Clicks.Select(click => click.Point), Is.EqualTo(new[] { new PixelPoint(x, y) }));
    }

    [TestCase("""{"window":10}""", ToolErrors.InvalidPlace)]
    [TestCase("""{"window":10,"x":1}""", ToolErrors.InvalidPlace)]
    [TestCase("""{"window":10,"cell":"A1"}""", ToolErrors.InvalidPlace)]
    [TestCase("""{"window":10,"x":-1,"y":3}""", ToolErrors.OutsideWindow)]
    [TestCase("""{"window":10,"x":30,"y":3}""", ToolErrors.OutsideWindow)]
    [TestCase("""{"screenshot_id":"seen"}""", ToolErrors.InvalidPlace)]
    [TestCase("""{"screenshot_id":"seen","x":27,"y":30}""", ToolErrors.InvalidPlace)]
    [TestCase("""{"screenshot_id":"seen","cell":"C1"}""", ToolErrors.InvalidPlace)]
    [TestCase("""{"screenshot_id":"seen","cell":"A1:B1"}""", ToolErrors.InvalidPlace)]
    [TestCase("""{"screenshot_id":"other","x":28,"y":28}""", ToolErrors.StaleScreenshot)]
    [TestCase("""{"window":10,"element_index":5}""", ToolErrors.ElementUnavailable)]
    public async Task Click_SendsNothing_WhenThereIsNoSuchPlace(string arguments, string expected)
    {
        Observe();

        var result = await ClickAsync(arguments).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(expected));
        Assert.That(_desktop.Clicks, Is.Empty);
    }

    [Test]
    public async Task Click_NeedsAFreshPicture_AfterInput()
    {
        Observe();

        var first = await ClickAsync("""{"screenshot_id":"seen","cell":"A1"}""").ConfigureAwait(false);
        var second = await ClickAsync("""{"screenshot_id":"seen","cell":"A1"}""").ConfigureAwait(false);

        Assert.That(new[] { first.Error, second.Error }, Is.EqualTo(new[] { null, ToolErrors.StaleScreenshot }));
    }

    [Test]
    public async Task Click_ReportsAWindowThatComesToTheFront()
    {
        _desktop.ComesToFront = _ => true;

        var result = await ClickAsync("""{"window":10,"x":4,"y":3}""").ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("sent, and the window came to the front"));
    }

    private void Observe()
    {
        var frames = _desktop.Get<FrameStore>();
        var save = new ControlInfo(4, 0, "Button", "Save", string.Empty, true, false, Place, null, null, null);
        var count = _desktop.Get<InputGate>().Count(10);
        var frame = frames.Store(_desktop.Windows[0], [save], new WindowImage(30, 10, new byte[1200]), count);
        _seen = frames.AddPicture(frame, new RegionView(new PixelRect(0, 0, 30, 10), Grid: 2, Scale: 0.5));
    }

    private ValueTask<ToolResult> ClickAsync(string arguments)
    {
        return _desktop.CallAsync("click", arguments.Replace("seen", _seen, StringComparison.Ordinal));
    }
}
