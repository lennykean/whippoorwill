using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

using NUnit.Framework;

using SkiaSharp;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Test.Core;

[TestFixture("chrome", Category = "chrome")]
[TestFixture("msedge", Category = "msedge")]
[TestFixture("brave", Category = "brave")]
[TestFixture("opera", Category = "opera")]
[TestFixture("vivaldi", Category = "vivaldi")]
[NonParallelizable]
public sealed class BrowserCaptureTests(string browserName)
{
    private const string Desktop = "covered";

    [Test]
    [PrivateDesktop(Desktop)]
    public void Look_RefreshesACoveredPage_AndLetsItStopDrawingAgain()
    {
        WithCoveredPage((desktop, page) =>
        {
            var look = page.Call("get_window_state", "{}");
            Assert.That(Center(look), Is.EqualTo(SKColors.Lime));
            page.Expect("state[2]");
            var cached = desktop.Call(
                "inspect_region",
                $$"""{"screenshot_id":"{{look.FindScreenshotId()}}","grid":0}""");
            Assert.That(Center(cached), Is.EqualTo(SKColors.Lime));
            var fresh = page.Call("inspect_region", """{"grid":0}""");
            Assert.That(Center(fresh), Is.EqualTo(SKColors.Blue));
            page.Expect("state[3]");
        });
    }

    [Test]
    [PrivateDesktop(Desktop)]
    public void Wait_RefreshesACoveredPage_AndLetsItStopDrawingAgain()
    {
        WithCoveredPage((_, page) =>
        {
            var settled = page.Call("wait_for", """{"condition":"settled","include_screenshot":true}""");
            Assert.That(Center(settled), Is.EqualTo(SKColors.Lime));
            page.Expect("state[2]");
            page.Call("get_window_state", """{"include_screenshot":false}""");
            page.Expect("state[3]");
        });
    }

    private static SKColor Center(ToolResult result)
    {
        Assert.That(result.Png, Is.Not.Null, result.Text);
        using var bitmap = SKBitmap.Decode(result.Png);
        return bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
    }

    /// <summary>Covers a page that changes its color each time it stops drawing.</summary>
    private void WithCoveredPage(Action<RealDesktop, BrowserPage> exercise)
    {
        using var desktop = new RealDesktop();
        using var browser = new TestBrowser(PrivateDesktopAttribute.GetName(Desktop), browserName)
        {
            UseDefaultRendering = true
        };

        // Only a fresh frame can show the color set after painting stopped.
        var page = browser.Open(
            desktop,
            """
            <body style="background:red"><p id=state>start</p>
            <script>
            STOPWATCH
            setInterval(() => {
                if (hasStopped()) document.body.style.background = ["red","lime","blue","yellow"][stops];
                state.textContent = stops;
            }, 20);
            </script>
            """.Replace("STOPWATCH", TestBrowser.StopWatch),
            hasAddressBar: true);

        page.Expect("state[0]");
        var catalog = desktop.Get<IWindowCatalog>();
        var window = catalog.Enumerate().Single(w => w.Title.StartsWith("Page ", StringComparison.Ordinal));
        var win32 = desktop.Get<IWin32Platform>();
        var bounds = win32.GetWindowBounds(window.Handle)!.Value;
        Assert.That(() => Center(page.Call("inspect_region", """{"grid":0}""")), Is.EqualTo(SKColors.Red)
            .After(3).Seconds.PollEvery(100).MilliSeconds);

        var cover = desktop.Show();
        cover.Bounds = new Rectangle(bounds.X - 50, bounds.Y - 50, bounds.Width + 100, bounds.Height + 100);
        cover.TopMost = true;
        Application.DoEvents();
        page.Expect("state[1]");
        Assert.That(catalog.MayHaveStaleFrame(window), Is.True);
        var front = win32.GetForegroundWindow();

        exercise(desktop, page);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(win32.GetForegroundWindow(), Is.EqualTo(front));
        Assert.That(win32.GetWindowBounds(window.Handle), Is.EqualTo(bounds));
        Assert.That(catalog.MayHaveStaleFrame(window), Is.True);
    }
}
