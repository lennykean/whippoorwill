using System;
using System.Linq;
using System.Threading.Tasks;

using NUnit.Framework;

using SkiaSharp;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class WaitForAfterInputTests
{
    private const string Results = """{"x":0,"y":0,"width":10,"height":10}""";
    private const string Status = """{"x":10,"y":0,"width":10,"height":10}""";

    private byte[] _shades = null!;
    private FakeDesktop _desktop = null!;

    [SetUp]
    public void SetUp()
    {
        _shades = new byte[3];
        _desktop = new FakeDesktop(
            FakeDesktop.CreateWindow(10, "Demo", "Open"),
            FakeDesktop.CreateWindow(20, "Other", "Other"))
        {
            Capture = _ => Paint()
        };
    }

    [TearDown]
    public void TearDown()
    {
        _desktop.Dispose();
    }

    [Test]
    public async Task NewWindow_ReportsTheDialog_WhenItOpenedDuringTheClick()
    {
        _desktop.OnClick = () => OpenDialog(200, owner: 10);
        await ClickAsync(10).ConfigureAwait(false);

        var result = await WaitAsync(10, "new_window").ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("after 0 ms\n200 Demo dialog of "));
    }

    [Test]
    public async Task NewWindow_TimesOut_WhenTheDialogWasAlreadyReported()
    {
        _desktop.OnClick = () => OpenDialog(200, owner: 10);
        await ClickAsync(10).ConfigureAwait(false);
        await WaitAsync(10, "new_window").ConfigureAwait(false);

        var result = await WaitAsync(10, "new_window").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WaitTimeout));
    }

    [Test]
    public async Task NewWindow_TimesOut_WhenTheDialogWasOpenBeforeTheClick()
    {
        OpenDialog(200, owner: 10);
        await ClickAsync(10).ConfigureAwait(false);

        var result = await WaitAsync(10, "new_window").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WaitTimeout));
    }

    [Test]
    public async Task NewWindow_ReportsTheDialog_WhenAnotherAppWasClickedInBetween()
    {
        _desktop.OnClick = () => OpenDialog(200, owner: 10);
        await ClickAsync(10).ConfigureAwait(false);
        _desktop.OnClick = () => { };
        await ClickAsync(20).ConfigureAwait(false);

        var result = await WaitAsync(10, "new_window").ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("after 0 ms\n200 Demo dialog of "));
    }

    [Test]
    public async Task NewWindow_ReportsTheDialog_WhenAnotherSessionClickedInBetween()
    {
        var sessions = _desktop.Get<ISessionContext>();
        _desktop.OnClick = () => OpenDialog(200, owner: 10);
        await ClickAsync(10).ConfigureAwait(false);
        _desktop.OnClick = () => { };
        using (sessions.Enter("other"))
        {
            await ClickAsync(10).ConfigureAwait(false);
        }

        var result = await WaitAsync(10, "new_window").ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("after 0 ms\n200 Demo dialog of "));
    }

    [Test]
    public async Task NewWindow_ReportsTheDialog_WhenTheNextClickFailed()
    {
        _desktop.OnClick = () => OpenDialog(200, owner: 10);
        await ClickAsync(10).ConfigureAwait(false);
        var failed = await _desktop.CallAsync("click", """{"window":10,"x":25,"y":5,"screenshot_id":"stale"}""")
            .ConfigureAwait(false);

        var result = await WaitAsync(10, "new_window").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(failed.Error, Is.EqualTo(ToolErrors.StaleScreenshot));
        Assert.That(result.Text, Does.StartWith("after 0 ms\n200 Demo dialog of "));
    }

    [Test]
    public async Task NewWindow_ReportsOnlyTheNewestDialog_WhenADialogOpenedAnother()
    {
        _desktop.OnClick = () => OpenDialog(200, owner: 10);
        await ClickAsync(10).ConfigureAwait(false);
        _desktop.OnClick = () => OpenDialog(300, owner: 200);
        await ClickAsync(200).ConfigureAwait(false);

        var result = await WaitAsync(10, "new_window").ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("after 0 ms\n300 Demo dialog of "));
    }

    [Test]
    public async Task NewWindow_ReportsTheDialog_WhenABatchTookAScreenshotInBetween()
    {
        _desktop.OnClick = () => OpenDialog(200, owner: 10);

        var result = await _desktop.CallAsync(
            "batch",
            """
            {
              "steps": [
                { "tool": "click", "arguments": { "window": 10, "x": 25, "y": 5 } },
                { "tool": "inspect_region", "arguments": { "window": 10, "grid": 0 } },
                { "tool": "wait_for", "arguments": { "window": 10, "condition": "new_window" } }
              ]
            }
            """).ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("3 of 3 steps done\n"));
    }

    [Test]
    public async Task TitleChanged_ReportsTheNewTitle_WhenItChangedDuringTheClick()
    {
        _desktop.OnClick = () => _desktop.Windows[0] = FakeDesktop.CreateWindow(10, "Demo", "Saved");
        await ClickAsync(10).ConfigureAwait(false);

        var result = await WaitAsync(10, "title_changed").ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("after 0 ms\n10 Demo \"Saved\""));
    }

    [Test]
    public async Task TitleChanged_Matches_WhenAClickDuringTheWaitChangedTheTitle()
    {
        _desktop.OnClick = () => _desktop.Windows[0] = FakeDesktop.CreateWindow(10, "Demo", "Saved");
        _desktop.OnDelay = () => _ = ClickAsync(10).AsTask();

        var result = await WaitAsync(10, "title_changed").ConfigureAwait(false);

        Assert.That(result.Error, Is.Null);
    }

    [Test]
    public async Task TitleChanged_TimesOut_WhenTheChangeWasAlreadyReported()
    {
        _desktop.OnClick = () => _desktop.Windows[0] = FakeDesktop.CreateWindow(10, "Demo", "Saved");
        await ClickAsync(10).ConfigureAwait(false);
        await WaitAsync(10, "title_changed").ConfigureAwait(false);

        var result = await WaitAsync(10, "title_changed").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WaitTimeout));
    }

    [Test]
    public async Task NewWindow_ReportsTheDialog_WhenTheNewTitleWasReportedFirst()
    {
        _desktop.OnClick = () =>
        {
            _desktop.Windows[0] = FakeDesktop.CreateWindow(10, "Demo", "Saving");
            OpenDialog(200, owner: 10);
        };
        await ClickAsync(10).ConfigureAwait(false);
        await WaitAsync(10, "title_changed").ConfigureAwait(false);

        var result = await WaitAsync(10, "new_window").ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("after 0 ms\n200 Demo dialog of "));
    }

    [Test]
    public async Task Changed_Matches_WhenTheRegionChangedDuringTheClick()
    {
        await LookAsync(10).ConfigureAwait(false);
        _desktop.OnClick = () => _shades[0] = 1;
        await ClickAsync(10).ConfigureAwait(false);

        var result = await WaitAsync(10, "changed", Results).ConfigureAwait(false);

        Assert.That(result.Error, Is.Null);
    }

    [Test]
    public async Task Changed_TimesOut_WhenTheChangeWasAlreadyReported()
    {
        await LookAsync(10).ConfigureAwait(false);
        _desktop.OnClick = () => _shades[0] = 1;
        await ClickAsync(10).ConfigureAwait(false);
        await WaitAsync(10, "changed", Results).ConfigureAwait(false);

        var result = await WaitAsync(10, "changed", Results).ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WaitTimeout));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Changed_NeedsANewLook_WhenThePictureWasDropped(bool readsOutline)
    {
        await LookAsync(10).ConfigureAwait(false);
        _shades[0] = 1;
        await Task.Delay(FrameStore.PictureLifetime, _desktop.Get<TimeProvider>()).ConfigureAwait(false);
        _desktop.Get<FrameStore>().DropUnusedPictures();
        if (readsOutline)
        {
            _desktop.Get<FrameStore>().Store(_desktop.Windows[0], [], null, 0);
        }

        var dropped = await WaitAsync(10, "changed", Results).ConfigureAwait(false);
        await LookAsync(10).ConfigureAwait(false);
        var looked = await WaitAsync(10, "changed", Results).ConfigureAwait(false);

        Assert.That(new[] { dropped.Error, looked.Error }, Is.EqualTo(new[]
        {
            ToolErrors.StaleScreenshot, ToolErrors.WaitTimeout
        }));
    }

    [Test]
    public async Task Changed_WaitsForTheNextChange_WhenNoPictureWasEverTaken()
    {
        _desktop.OnDelay = () => _shades[0] = 1;

        var result = await WaitAsync(10, "changed", Results).ConfigureAwait(false);

        Assert.That(result.Error, Is.Null);
    }

    [Test]
    public async Task Changed_Matches_WhenAnotherRegionWasReportedFirst()
    {
        await LookAsync(10).ConfigureAwait(false);
        _desktop.OnClick = () => _shades = [1, 1, 0];
        await ClickAsync(10).ConfigureAwait(false);
        await WaitAsync(10, "changed", Results).ConfigureAwait(false);

        var result = await WaitAsync(10, "changed", Status).ConfigureAwait(false);

        Assert.That(result.Error, Is.Null);
    }

    [Test]
    public async Task Changed_TimesOut_WhenOnlyTheButtonChanged()
    {
        await LookAsync(10).ConfigureAwait(false);
        _desktop.OnClick = () => _shades[2] = 1;
        await ClickAsync(10).ConfigureAwait(false);

        var result = await WaitAsync(10, "changed", Results).ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WaitTimeout));
    }

    [Test]
    public async Task Changed_WaitsForTheNextChange_WhenNoRegionIsGiven()
    {
        await LookAsync(10).ConfigureAwait(false);
        _desktop.OnClick = () => _shades[2] = 1;
        await ClickAsync(10).ConfigureAwait(false);
        var polls = 0;
        _desktop.OnDelay = () => _shades[0] = (byte)(++polls / 3);

        var result = await _desktop.CallAsync("wait_for", """{"window":10,"condition":"changed"}""")
            .ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.Null);
        Assert.That(polls, Is.EqualTo(3));
    }

    [Test]
    public async Task Screenshot_IsClickable_WhenTheWindowIsLargerThanTheImageLimit()
    {
        _desktop.Windows[0] = FakeDesktop.CreateWindow(10, "Demo", "Open", width: 3072, height: 1000);
        _desktop.Capture = window => new WindowImage(3072, 1000, new byte[3072 * 1000 * 4]);
        var wait = await _desktop.CallAsync(
            "wait_for",
            """{"window":10,"condition":"title_contains","text":"open","include_screenshot":true}""")
            .ConfigureAwait(false);

        await _desktop
            .CallAsync("click", $$"""{"screenshot_id":"{{wait.FindScreenshotId()}}","x":768,"y":100}""")
            .ConfigureAwait(false);

        using var image = SKBitmap.Decode(wait.Png);
        using var scope = Assert.EnterMultipleScope();
        Assert.That(image.Width, Is.EqualTo(1536));
        Assert.That(_desktop.Clicks[0].Point, Is.EqualTo(new PixelPoint(1536, 200)));
    }

    private void OpenDialog(int id, int owner)
    {
        _desktop.Open(id, "Demo", WindowKind.Dialog, owner);
    }

    /// <summary>Paints three adjacent 10×10 regions for results, status and the button.</summary>
    private WindowImage Paint()
    {
        return new WindowImage(30, 10, [.. Enumerable.Range(0, 30 * 10 * 4).Select(i => _shades[i / 4 % 30 / 10])]);
    }

    private ValueTask<ToolResult> LookAsync(int id)
    {
        return _desktop.CallAsync("inspect_region", $$"""{"window":{{id}},"grid":0}""");
    }

    private ValueTask<ToolResult> ClickAsync(int id)
    {
        return _desktop.CallAsync("click", $$"""{"window":{{id}},"x":25,"y":5}""");
    }

    private ValueTask<ToolResult> WaitAsync(int id, string condition, string region = "null")
    {
        return _desktop.CallAsync(
            "wait_for",
            $$"""{"window":{{id}},"condition":"{{condition}}","region":{{region}},"timeout_ms":100}""");
    }
}
