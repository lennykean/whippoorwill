using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class BatchTests
{
    private const string Click = """{"tool":"click","arguments":{"window":10,"x":1,"y":1}}""";
    private const string ClickAndPause = """{"tool":"click","arguments":{"window":10,"x":1,"y":1},"delay_ms":5}""";

    private FakeDesktop _desktop = null!;
    private int _clicks;

    [SetUp]
    public void SetUp()
    {
        _clicks = 0;
        _desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "Demo", "Demo"))
        {
            OnClick = () => _clicks++
        };
    }

    [TearDown]
    public void TearDown()
    {
        _desktop.Dispose();
    }

    [TestCase("clipboard_paste")]
    [TestCase("launch_app")]
    [TestCase("batch")]
    [TestCase("no_such_tool")]
    public async Task Batch_RunsNothing_WhenAStepIsNotAllowed(string tool)
    {
        var result = await RunAsync(steps: [Click, $$"""{"tool":"{{tool}}"}"""]).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Is.EqualTo($"invalid_arguments: {tool} cannot be a step."));
        Assert.That(_clicks, Is.Zero);
    }

    [TestCase("""{"tool":"list_windows"}""")]
    [TestCase("""{"tool":"list_windows","arguments":null}""")]
    [TestCase("""{"tool":"list_windows","arguments":{}}""")]
    [TestCase("""{"tool":"list_windows","arguments":{"session":"tester"}}""")]
    public async Task Batch_ReturnsWhatAStepAnswers(string step)
    {
        var result = await RunAsync(steps: [Click, step]).ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("2 of 2 steps done\nstep 2 (list_windows): 10 Demo \"Demo\""));
    }

    [Test]
    public async Task Batch_KeepsNoPictures_WhenItIsOver()
    {
        var pictures = new List<WeakReference>();
        using var desktop = new FakeDesktop
        {
            Capture = window =>
            {
                var pixels = new byte[window.Width * window.Height * 4];
                pictures.Add(new WeakReference(pixels));
                return new WindowImage(window.Width, window.Height, pixels);
            }
        };

        for (var id = 1; id <= 40; id++)
        {
            desktop.Windows.Add(FakeDesktop.CreateWindow(id, "Demo", "Demo"));
            await desktop.CallAsync("inspect_region", $$"""{"window":{{id}},"grid":0}""").ConfigureAwait(false);
            await desktop
                .CallAsync("batch", $$$"""{"window":{{{id}}},"steps":[{"tool":"click","arguments":{"x":1,"y":1}}]}""")
                .ConfigureAwait(false);
        }

        desktop.ForgetCalls();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.That(pictures.Count(picture => picture.IsAlive), Is.LessThanOrEqualTo(FrameStore.MaxFrames));
    }

    [Test]
    public async Task Batch_CannotUseAPicture_ThatWasOldBeforeIt()
    {
        var picture = await _desktop.CallAsync("inspect_region", """{"window":10,"grid":0}""").ConfigureAwait(false);
        var id = picture.FindScreenshotId();
        var aim = $$$"""{"tool":"click","arguments":{"screenshot_id":"{{{id}}}","x":5,"y":5}}""";
        await _desktop.CallAsync("click", """{"window":10,"x":1,"y":1}""").ConfigureAwait(false);

        var result = await _desktop.CallAsync("batch", $$"""{"steps":[{{Click}},{{aim}}]}""").ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("1 of 2 steps done\nstep 2 (click) failed with stale_screenshot"));
    }

    [Test]
    public async Task Batch_CanUseAPictureTwice_AfterAnotherLookInBetween()
    {
        using var desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "Demo", "Demo"));
        var picture = await desktop.CallAsync("inspect_region", """{"window":10,"grid":0}""").ConfigureAwait(false);
        var id = picture.FindScreenshotId();
        var click = $$$"""{"tool":"click","arguments":{"screenshot_id":"{{{id}}}","x":5,"y":5}}""";
        var look = """{"tool":"inspect_region","arguments":{"window":10}}""";

        var result = await desktop
            .CallAsync("batch", $$"""{"steps":[{{click}},{{look}},{{click}}]}""")
            .ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("3 of 3 steps done"));
    }

    [TestCase("""{"steps":[null]}""")]
    [TestCase("""{"steps":[{"tool":"click","x":1,"y":1}]}""")]
    [TestCase("""{"steps":[{"tool":"click","arguments":{"x":1,"x":2}}]}""")]
    [TestCase("""{"steps":[{"tool":"click","delay_ms":6000}]}""")]
    public async Task Batch_SaysWhatIsWrong_WhenAStepMakesNoSense(string arguments)
    {
        using var desktop = new FakeDesktop();

        var result = await desktop.CallAsync("batch", arguments).ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.InvalidArguments));
    }

    [Test]
    public async Task Batch_StopsAtTheFirstError()
    {
        const string wrong = """{"tool":"click","arguments":{"window":10,"x":99,"y":1}}""";

        var result = await RunAsync(steps: [Click, wrong, Click]).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.Null);
        Assert.That(result.Text, Does.StartWith("1 of 3 steps done\nstep 2 (click) failed with outside_window: "));
        Assert.That(_clicks, Is.EqualTo(1));
    }

    [Test]
    public async Task Batch_UsesItsWindow_ForEveryStepWithoutOne()
    {
        const string step = """{"tool":"click","arguments":{"x":1,"y":1}}""";

        var result = await _desktop
            .CallAsync("batch", $$"""{"window":10,"steps":[{{step}},{"tool":"barrel_roll"},{{step}}]}""")
            .ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Does.StartWith("3 of 3 steps done"));
        Assert.That(_clicks, Is.EqualTo(2));
    }

    [TestCase("""{"window":10,"screenshot_id":"seen","x":30,"y":30}""")]
    [TestCase("""{"screenshot_id":"seen","cell":"A1"}""")]
    public async Task Batch_UsesItsPictureInEveryStep(string click)
    {
        click = click.Replace("seen", Observe(), StringComparison.Ordinal);
        _desktop.OnClick = () => ChangeWindow(window => window with { Title = "*Demo" });
        var step = $$"""{"tool":"click","arguments":{{click}}}""";

        var result = await RunAsync(steps: [step, step, step]).ConfigureAwait(false);
        var afterwards = await _desktop.CallAsync("click", click).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Is.EqualTo("3 of 3 steps done"));
        Assert.That(afterwards.Error, Is.EqualTo(ToolErrors.StaleScreenshot));
    }

    [Test]
    public async Task Batch_Stops_WhenTheWindowOfItsPictureHasMoved()
    {
        var step = """{"tool":"click","arguments":{"screenshot_id":"seen","cell":"A1"}}"""
            .Replace("seen", Observe(), StringComparison.Ordinal);
        _desktop.OnClick = () => ChangeWindow(window => window with { Left = 5 });

        var result = await RunAsync(steps: [step, step]).ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("1 of 2 steps done\nstep 2 (click) failed with window_changed"));
    }

    [Test]
    public async Task Batch_DoesNotZoomIntoAnOutdatedPicture()
    {
        var zoom = """{"tool":"inspect_region","arguments":{"screenshot_id":"seen"}}"""
            .Replace("seen", Observe(), StringComparison.Ordinal);

        var result = await RunAsync(steps: [Click, zoom]).ConfigureAwait(false);

        Assert.That(result.Text, Does.Contain("step 2 (inspect_region) failed with stale_screenshot"));
    }

    [Test]
    public async Task StopOnNewWindow_StopsAndNamesTheWindow_WhenAStepOpensOne()
    {
        _desktop.Open(100, "Demo", WindowKind.Popup, owner: 10);
        _desktop.OnClick = () => _desktop.Open(200 + _clicks++, "Demo", WindowKind.Menu, owner: 10);

        var result = await RunAsync(stopOnNewWindow: "true", steps: [ClickAndPause, Click]).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(
            result.Text, Is.EqualTo("1 of 2 steps done\nstopped because of a new window:\n200 Demo menu of 10"));
        Assert.That(_clicks, Is.EqualTo(1));
    }

    [Test]
    public async Task StopOnNewWindow_StopsAfterThePause_WhenItOpensLate()
    {
        _desktop.OnDelay = () => _desktop.Open(200, "Demo", WindowKind.Dialog, owner: 10);

        var result = await RunAsync(stopOnNewWindow: "true", steps: [ClickAndPause, Click]).ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("1 of 2 steps done\nstopped"));
    }

    [TestCase("Demo", WindowKind.Tooltip, 10)]
    [TestCase("Other", WindowKind.Dialog, 99)]
    public async Task StopOnNewWindow_RunsEveryStep_WhenItIsATooltipOrFromAnotherApp(
        string app,
        WindowKind kind,
        int owner)
    {
        _desktop.OnClick = () => _desktop.Open(200 + _clicks++, app, kind, owner);

        var result = await RunAsync(stopOnNewWindow: "true", steps: [Click, Click]).ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("2 of 2 steps done"));
    }

    [Test]
    public async Task Batch_RunsEveryStep_WhenItNeedNotStopForNewWindows()
    {
        _desktop.OnClick = () => _desktop.Open(200, "Demo", WindowKind.Popup, owner: 10);

        var result = await RunAsync(steps: [Click, Click]).ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("2 of 2 steps done"));
    }

    [TestCase("true", "1 of 2 steps done, and the window came to the front\nstep 2 (click) failed with window_changed")]
    [TestCase("false", "2 of 2 steps done, and the window came to the front")]
    public async Task Batch_ReportsAWindowThatCameToTheFront_AndStopsOnlyIfAsked(string stop, string expected)
    {
        _desktop.OnClick = () => ChangeWindow(window => window with { Foreground = true });

        var result = await _desktop
            .CallAsync("batch", $$"""{"steps":[{{Click}},{{Click}}],"stop_on_foreground_change":{{stop}}}""")
            .ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith(expected));
    }

    [Test]
    public async Task Batch_WatchesTheForegroundOnce_AfterTheLastStep()
    {
        var watched = new List<int>();
        _desktop.ComesToFront = _ =>
        {
            watched.Add(_clicks);
            return true;
        };

        var result = await RunAsync(steps: [Click, Click, Click]).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Is.EqualTo("3 of 3 steps done, and the window came to the front"));
        Assert.That(watched, Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public async Task Batch_UsesItsWindow_WhenAWaitOnlyNamesAPicture()
    {
        var picture = await _desktop
            .CallAsync("inspect_region", """{"window":10,"grid":0,"scale":1}""")
            .ConfigureAwait(false);
        var wait = """
            {"tool":"wait_for","arguments":{"condition":"settled","screenshot_id":"seen",
            "region":{"x":1,"y":1,"width":5,"height":5}}}
            """.Replace("seen", picture.FindScreenshotId(), StringComparison.Ordinal);

        var result = await _desktop
            .CallAsync("batch", $$"""{"window":10,"steps":[{{Click}},{{wait}}]}""")
            .ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("2 of 2 steps done"));
    }

    [Test]
    public async Task StopOnForegroundChange_Stops_WhenTheNextStepIsForAnotherWindow()
    {
        const string other = """{"tool":"click","arguments":{"window":20,"x":1,"y":1}}""";
        _desktop.Windows.Add(FakeDesktop.CreateWindow(20, "Other", "Other"));
        _desktop.OnClick = () => ChangeWindow(window => window with { Foreground = true });

        var result = await _desktop
            .CallAsync("batch", $$"""{"steps":[{{Click}},{{other}}],"stop_on_foreground_change":true}""")
            .ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("1 of 2 steps done, and the window came to the front\nstep 2"));
    }

    private string Observe()
    {
        var frames = _desktop.Get<FrameStore>();
        var count = _desktop.Get<InputGate>().Count(10);
        var frame = frames.Store(_desktop.Windows[0], [], new WindowImage(30, 10, new byte[1200]), count);
        return frames.AddPicture(frame, new RegionView(new PixelRect(0, 0, 30, 10), Grid: 2, Scale: 1));
    }

    private void ChangeWindow(Func<WindowInfo, WindowInfo> change)
    {
        _desktop.Windows[0] = change(_desktop.Windows[0]);
    }

    private ValueTask<ToolResult> RunAsync(string stopOnNewWindow = "false", params string[] steps)
    {
        return _desktop.CallAsync(
            "batch", $$"""{"steps":[{{string.Join(',', steps)}}],"stop_on_new_window":{{stopOnNewWindow}}}""");
    }
}
