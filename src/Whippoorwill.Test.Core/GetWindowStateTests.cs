using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using SkiaSharp;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class GetWindowStateTests
{
    private FakeDesktop _desktop = null!;

    [SetUp]
    public void SetUp()
    {
        _desktop = new FakeDesktop(
            FakeDesktop.CreateWindow(10, "Demo", "Demo", width: 320, height: 240),
            FakeDesktop.CreateWindow(20, "Twin", "One"),
            FakeDesktop.CreateWindow(30, "Twin", "Two"));
    }

    [TearDown]
    public void TearDown()
    {
        _desktop.Dispose();
    }

    [TestCase("""{"app":"demo.exe","grid":0}""", 0)]
    [TestCase("""{"window":10,"grid":4}""", 28)]
    public async Task GetWindowState_ReturnsAPictureThatCanBeClicked(string arguments, int margin)
    {
        var state = await _desktop.CallAsync("get_window_state", arguments).ConfigureAwait(false);
        var click = $$"""{"screenshot_id":"{{state.FindScreenshotId()}}","x":{{margin + 7}},"y":{{margin + 8}}}""";
        var clicked = await _desktop.CallAsync("click", click).ConfigureAwait(false);

        using var image = SKBitmap.Decode(state.Png);
        using var scope = Assert.EnterMultipleScope();
        Assert.That(image.Width, Is.EqualTo(320 + margin));
        Assert.That(clicked.Text, Is.EqualTo("sent"));
        Assert.That(_desktop.Clicks[0].Point, Is.EqualTo(new PixelPoint(7, 8)));
    }

    [Test]
    public async Task GetWindowState_ReturnsTheControlsWithoutAPicture_WhenThatIsEnough()
    {
        SetUpControls(new ControlInfo(
            0, 0, "Button", "Ok", "ok", true, false, new PixelRect(5, 6, 20, 10), null, null, null));

        var state = await _desktop
            .CallAsync("get_window_state", """{"window":10,"include_screenshot":false}""")
            .ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(state.Text, Is.EqualTo("window 10 Demo \"Demo\", 320x240\n0 Button \"Ok\" @15,11"));
        Assert.That(state.Png, Is.Null);
    }

    [Test]
    public async Task GetWindowState_SaysSo_WhenTheWindowTellsOrShowsNothing()
    {
        _desktop.Capture = _ => null;

        var state = await _desktop.CallAsync("get_window_state", """{"window":10}""").ConfigureAwait(false);

        Assert.That(state.Text, Is.EqualTo(
            "window 10 Demo \"Demo\", 320x240, no picture of it could be taken\n" +
            "The window does not tell its controls. Use the picture."));
    }

    [Test]
    public async Task GetWindowState_NamesTheWindows_WhenAnAppHasSeveral()
    {
        var result = await _desktop.CallAsync("get_window_state", """{"app":"twin"}""").ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo(
            "ambiguous_window: Pass one of these as window:\n20 Twin \"One\"\n30 Twin \"Two\""));
    }

    [Test]
    public async Task GetWindowState_FindsTheWindowOfAnApp_WhenItShowsADialog()
    {
        _desktop.Open(11, "Demo", WindowKind.Dialog, owner: 10);

        var state = await _desktop.CallAsync("get_window_state", """{"app":"demo"}""").ConfigureAwait(false);

        Assert.That(state.Text, Does.StartWith("window 10 "));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task GetWindowState_ReturnsNoHalfList_WhenTheWindowHangs(bool fromTheStart)
    {
        _desktop.Hung = fromTheStart;
        Mock.Get(_desktop.Get<IWindowInspector>())
            .Setup(x => x.InspectControls(
                It.IsAny<WindowInfo>(), It.IsAny<InspectionOptions>(), It.IsAny<CancellationToken>()))
            .Callback(() => _desktop.Hung = true);

        var state = await _desktop.CallAsync("get_window_state", """{"window":10}""").ConfigureAwait(false);

        Assert.That(state.Error, Is.EqualTo(ToolErrors.WindowUnresponsive));
    }

    [Test]
    public async Task GetWindowState_SaysThatTheWindowIsBusy_WhenNothingComesBack()
    {
        _desktop.Capture = _ => null;
        _desktop.Busy = true;

        var state = await _desktop.CallAsync("get_window_state", """{"window":10}""").ConfigureAwait(false);

        Assert.That(state.Error, Is.EqualTo(ToolErrors.WindowUnresponsive));
    }

    [TestCase("get_window_state")]
    [TestCase("inspect_region")]
    public async Task EveryLook_IsOld_WhenAnotherProcessSentInputDuringIt(string tool)
    {
        _desktop.Capture = window =>
        {
            _desktop.Get<IInputShare>().Add(window.Handle);
            return new WindowImage(window.Width, window.Height, new byte[window.Width * window.Height * 4]);
        };
        var look = await _desktop.CallAsync(tool, """{"window":10}""").ConfigureAwait(false);

        var click = await _desktop
            .CallAsync("click", $$"""{"screenshot_id":"{{look.FindScreenshotId()}}","x":50,"y":50}""")
            .ConfigureAwait(false);

        Assert.That(click.Error, Is.EqualTo(ToolErrors.StaleScreenshot));
    }

    [Test]
    public async Task GetWindowState_LooksAgain_WhenTheWindowWasBusyForAMoment()
    {
        var looks = 0;
        _desktop.Capture = window => ++looks == 1
            ? null
            : new WindowImage(window.Width, window.Height, new byte[window.Width * window.Height * 4]);

        var state = await _desktop.CallAsync("get_window_state", """{"window":10}""").ConfigureAwait(false);

        Assert.That(state.Png, Is.Not.Null);
    }

    [TestCase("get_window_state", """{"window":10}""")]
    [TestCase("inspect_region", """{"window":10}""")]
    [TestCase("wait_for", """{"window":10,"condition":"settled"}""")]
    public async Task EveryLook_WarnsThatItCanBeOld_WhenTheWindowStoppedDrawing(string tool, string arguments)
    {
        _desktop.StaleFramePossible = true;

        var result = await _desktop.CallAsync(tool, arguments).ConfigureAwait(false);

        Assert.That(result.Text, Does.Contain("\nOther windows cover this one completely"));
    }

    private void SetUpControls(params ControlInfo[] controls)
    {
        Mock.Get(_desktop.Get<IWindowInspector>())
            .Setup(x => x.InspectControls(
                It.IsAny<WindowInfo>(), It.IsAny<InspectionOptions>(), It.IsAny<CancellationToken>()))
            .Returns(new InspectedControls(controls));
    }
}
