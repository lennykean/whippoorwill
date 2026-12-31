using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;
using Whippoorwill.Core.Tools;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class DragHandlerTests
{
    [TestCase(25, null, 650)]
    [TestCase(2518, null, 6295)]
    [TestCase(100, 800, 125)]
    [TestCase(100, 50, 2000)]
    [TestCase(300, 10, 30000)]
    public void ComputeDurationMs_FollowsTheDistance(int distance, int? speed, int expected)
    {
        Assert.That(DragHandler.ComputeDurationMs(distance, speed), Is.EqualTo(expected));
    }

    [Test]
    public void ComputeDurationMs_EndsAtThirtySeconds()
    {
        Assert.That(
            Assert.Catch<ToolException>(() => DragHandler.ComputeDurationMs(301, 10))?.Error,
            Is.EqualTo(ToolErrors.InvalidDrag));
    }

    [TestCase("""{"window":10,"x":4,"y":3,"to_x":20,"to_y":5}""", 4, 20)]
    [TestCase("""{"window":10,"element_index":1,"to_element_index":2}""", 5, 25)]
    [TestCase("""{"window":10,"element_index":1,"to_x":7,"to_y":5}""", 5, 7)]
    public async Task Drag_TakesBothEndsInEveryForm(string arguments, int from, int to)
    {
        using var desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "Demo", "Demo"));
        desktop.Get<FrameStore>().Store(desktop.Windows[0], [CreateControl(1, 0), CreateControl(2, 20)], null, 0);

        var result = await desktop.CallAsync("drag", arguments).ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("sent"));
        Mock.Get(desktop.Get<IPointerDispatcher>()).Verify(x => x.DragAsync(
            It.Is<PointerTarget>(target => target.Point.X == from),
            It.Is<PointerTarget>(target => target.Point.X == to),
            650,
            It.IsAny<CancellationToken>()));
    }

    [TestCase(0, "\"to_x\":40,\"to_y\":40", 120)]
    [TestCase(5, "\"to_cell\":\"B2\"", 130)]
    public async Task Drag_UsesPictureForDestination_WhenStartingAtAnElement(int grid, string end, int expected)
    {
        using var desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "Demo", "Demo", 200, 200));
        var frames = desktop.Get<FrameStore>();
        var frame = frames.Store(desktop.Windows[0], [CreateControl(1, 0)], null, 0);
        var id = frames.AddPicture(frame, new RegionView(new PixelRect(100, 100, 100, 100), grid, 2));
        var args = $$"""{"window":10,"element_index":1,"screenshot_id":"{{id}}",{{end}}}""";

        var result = await desktop.CallAsync("drag", args).ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("sent"));
        Mock.Get(desktop.Get<IPointerDispatcher>()).Verify(x => x.DragAsync(
            It.IsAny<PointerTarget>(), It.Is<PointerTarget>(t => t.Point == new PixelPoint(expected, expected)),
            It.IsAny<int>(), It.IsAny<CancellationToken>()));
    }

    [Test]
    public async Task Drag_RejectsAStaleDestinationBeforeSendingInput()
    {
        using var desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "Demo", "Demo"));
        desktop.Get<FrameStore>().Store(desktop.Windows[0], [CreateControl(1, 0)], null, 0);
        const string arguments = """{"window":10,"element_index":1,"screenshot_id":"old","to_x":7,"to_y":5}""";

        var result = await desktop.CallAsync("drag", arguments).ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.StaleScreenshot));
        Mock.Get(desktop.Get<IPointerDispatcher>()).VerifyNoOtherCalls();
    }

    private static ControlInfo CreateControl(int index, int left)
    {
        var place = new PixelRect(left, 0, 10, 10);
        return new ControlInfo(index, 0, "Button", "Card", string.Empty, true, false, place, null, null, null);
    }
}
