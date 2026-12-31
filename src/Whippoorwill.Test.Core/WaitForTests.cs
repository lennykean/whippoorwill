using System.Threading.Tasks;

using NUnit.Framework;

using SkiaSharp;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class WaitForTests
{
    private const int Size = 16;
    private const string Corner = """{"x":8,"y":8,"width":8,"height":8}""";

    private byte[] _pixels = null!;
    private int _polls;
    private FakeDesktop _desktop = null!;

    [SetUp]
    public void SetUp()
    {
        _pixels = new byte[Size * Size * 4];
        _polls = 0;
        _desktop = new FakeDesktop(CreateWindow("Open"))
        {
            Capture = window => new WindowImage(
                window.Width, window.Height, _pixels[..(window.Width * window.Height * 4)]),
            OnDelay = () => _polls++
        };
    }

    [TearDown]
    public void TearDown()
    {
        _desktop.Dispose();
    }

    [TestCase("")]
    [TestCase(", \"text\": \"\"")]
    public async Task TitleContains_NeedsAText(string more)
    {
        var result = await WaitAsync("title_contains", more).ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("invalid_arguments: title_contains needs a text."));
    }

    [Test]
    public async Task Settled_NeedsAKnownPicture_WhenTheRegionRefersToOne()
    {
        var result = await WaitAsync("settled", $", \"region\": {Corner}, \"screenshot_id\": \"unknown\"")
            .ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.StaleScreenshot));
    }

    [Test]
    public async Task TitleChanged_ReturnsTheNewTitleAndAScreenshot()
    {
        _pixels[0] = 200;
        _desktop.OnDelay = () =>
        {
            if (++_polls == 2)
            {
                _desktop.Windows[0] = CreateWindow("Saved");
            }
        };

        var result = await WaitAsync("title_changed", """, "include_screenshot": true""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Does.Match("^after 200 ms, screenshot \\w{8}\n10 Demo \"Saved\"$"));
        Assert.That(ReadBlue(result, 0, 0), Is.EqualTo(200));
    }

    [Test]
    public async Task TitleChanged_ReturnsWaitTimeout_WhenTheTitleStays()
    {
        var result = await WaitAsync("title_changed", """, "timeout_ms": 100""").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WaitTimeout));
    }

    [Test]
    public async Task TitleChanged_ReturnsWindowNotFound_WhenTheWindowCloses()
    {
        _desktop.OnDelay = _desktop.Windows.Clear;

        var result = await WaitAsync("title_changed").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WindowNotFound));
    }

    [Test]
    public async Task TitleChanged_ReturnsWindowNotFound_WhenAnotherProcessReusedTheHandle()
    {
        _desktop.OnDelay = () => _desktop.Windows[0] = CreateWindow("Other") with { ProcessId = 99 };

        var result = await WaitAsync("title_changed").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WindowNotFound));
    }

    [Test]
    public async Task TitleContains_MatchesAtOnce_WhenTheTitleAlreadyHasTheText()
    {
        var result = await WaitAsync("title_contains", """, "text": "OPEN" """).ConfigureAwait(false);

        AssertMatchedAtOnce(result);
    }

    [Test]
    public async Task TitleContains_Matches_WhenTheTextAppearsLater()
    {
        _desktop.OnDelay = () => _desktop.Windows[0] = CreateWindow("All saved");

        var result = await WaitAsync("title_contains", """, "text": "SAVED" """).ConfigureAwait(false);

        Assert.That(result.Error, Is.Null);
    }

    [Test]
    public async Task NewWindow_ReturnsOnlyTheNewWindowOfTheApp()
    {
        _desktop.Open(100, "Demo", WindowKind.Dialog, owner: 10);
        _desktop.OnDelay = () =>
        {
            _polls++;
            _desktop.Open(200 + _polls, _polls == 1 ? "Another" : "Demo", WindowKind.Menu, owner: _polls * 5);
        };

        var result = await WaitAsync("new_window").ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo("after 200 ms\n202 Demo menu of 10"));
    }

    [TestCase("""{"x":-1,"y":0,"width":4,"height":4}""")]
    [TestCase("""{"x":0,"y":-1,"width":4,"height":4}""")]
    [TestCase("""{"x":0,"y":0,"width":0,"height":4}""")]
    [TestCase("""{"x":0,"y":0,"width":4,"height":0}""")]
    [TestCase("""{"x":12,"y":0,"width":8,"height":4}""")]
    [TestCase("""{"x":0,"y":12,"width":4,"height":8}""")]
    public async Task Changed_ReturnsInvalidRegion_WhenItIsNotInsideTheWindow(string region)
    {
        var result = await WaitAsync("changed", $""", "region": {region}""").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.InvalidRegion));
    }

    [Test]
    public async Task Changed_ReturnsWindowUnavailable_WhenTheWindowIsMinimized()
    {
        _desktop.Windows[0] = CreateWindow("Open") with { Minimized = true, Width = 0, Height = 0 };

        var result = await WaitAsync("changed", $""", "region": {Corner}""").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WindowUnavailable));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Changed_ReturnsWindowUnresponsive_WhenTheWindowHangs(bool fromTheStart)
    {
        _desktop.Hung = fromTheStart;
        _desktop.OnDelay = () => _desktop.Hung = true;

        var result = await WaitAsync("changed").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WindowUnresponsive));
    }

    [Test]
    public async Task Changed_IgnoresChangesOutsideTheRegion()
    {
        _desktop.OnDelay = () => SetBlue(++_polls == 1 ? 7 : 8, 8);

        var result = await WaitAsync("changed", $""", "region": {Corner}, "include_screenshot": true""")
            .ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(_polls, Is.EqualTo(2));
        Assert.That(ReadBlue(result, 8, 8), Is.EqualTo(200));
    }

    [Test]
    public async Task Changed_SeesTheChange_WhenACaptureFailsInBetween()
    {
        var capture = _desktop.Capture;
        _desktop.Capture = window => _polls == 1 ? null : capture(window);
        _desktop.OnDelay = () =>
        {
            _polls++;
            SetBlue(0, 0);
        };

        var result = await WaitAsync("changed").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.Null);
        Assert.That(_polls, Is.EqualTo(2));
        Assert.That(result.Png, Is.Null);
    }

    [Test]
    public async Task Changed_Matches_WhenTheWindowShrinksAndIsInspectedMeanwhile()
    {
        _desktop.OnDelay = () =>
        {
            _desktop.Windows[0] = CreateWindow("Open") with { Height = 10 };
            _ = _desktop.CallAsync("inspect_region", """{"window":10,"grid":0}""").AsTask();
        };

        var result = await WaitAsync("changed", $""", "region": {Corner}""").ConfigureAwait(false);

        Assert.That(result.Error, Is.Null);
    }

    [Test]
    public async Task Settled_WaitsUntilTheChangesHaveStoppedForLongEnough()
    {
        _desktop.OnDelay = () =>
        {
            if (++_polls <= 5)
            {
                _pixels[0]++;
            }
        };

        var result = await WaitAsync("settled", """, "stable_ms": 100, "include_screenshot": true""")
            .ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Does.StartWith("after 600 ms"));
        Assert.That(ReadBlue(result, 0, 0), Is.EqualTo(5));
    }

    [Test]
    public async Task Settled_StartsOver_WhenACaptureFails()
    {
        var capture = _desktop.Capture;
        _desktop.Capture = window => _polls == 1 ? null : capture(window);
        _desktop.OnDelay = () =>
        {
            _polls++;
        };

        var result = await WaitAsync("settled", """, "stable_ms": 50""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.Null);
        Assert.That(_polls, Is.EqualTo(3));
    }

    [Test]
    public async Task Settled_ReturnsWindowChanged_WhenTheRegionNoLongerFits()
    {
        _desktop.OnDelay = () => _desktop.Windows[0] = CreateWindow("Open") with { Width = 12 };

        var result = await WaitAsync("settled", $""", "region": {Corner}""").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.WindowChanged));
    }

    [Test]
    public async Task Changed_TakesTheRegionFromAPicture_WhenThatIsAnEnlargement()
    {
        var picture = await _desktop
            .CallAsync("inspect_region", """{"window":10,"grid":0,"scale":4}""")
            .ConfigureAwait(false);
        _desktop.OnDelay = () => SetBlue(++_polls == 1 ? 7 : 8, 8);

        var result = await WaitAsync(
            "changed",
            $$""","screenshot_id":"{{picture.FindScreenshotId()}}","region":{"x":32,"y":32,"width":32,"height":32}""")
            .ConfigureAwait(false);

        Assert.That(result.Text, Does.StartWith("after 200 ms"));
    }

    private static WindowInfo CreateWindow(string title)
    {
        return FakeDesktop.CreateWindow(10, "Demo", title, Size, Size);
    }

    private static int ReadBlue(ToolResult result, int x, int y)
    {
        using var image = SKBitmap.Decode(result.Png);
        return image.GetPixel(x, y).Blue;
    }

    private void SetBlue(int x, int y)
    {
        _pixels[((y * Size) + x) * 4] = 200;
    }

    private void AssertMatchedAtOnce(ToolResult result)
    {
        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Does.StartWith("after 0 ms\n"));
        Assert.That(_polls, Is.Zero);
    }

    private ValueTask<ToolResult> WaitAsync(string condition, string more = "")
    {
        return _desktop.CallAsync("wait_for", $$"""{"window":10,"condition":"{{condition}}"{{more}}}""");
    }
}
