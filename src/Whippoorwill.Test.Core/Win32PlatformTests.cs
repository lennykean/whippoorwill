using System.Linq;

using Microsoft.Extensions.DependencyInjection;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

using Windows.Graphics.Capture;

namespace Whippoorwill.Test.Core;

[TestFixture]
[NonParallelizable]
public sealed class Win32PlatformTests
{
    [Test]
    public void FindKey_KnowsFunctionKeysButNoChords()
    {
        var functionKeys = Enumerable.Range(1, 12).Select(number => Win32Keys.Find($"F{number}"));
        var others = new[] { "Insert", "a", "7", " ", "Enter" }.Select(Win32Keys.Find);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(functionKeys, Is.EqualTo(Enumerable.Range(0x70, 12)));
        Assert.That(others, Is.EqualTo(new[] { 0x2D, 'A', '7', ' ', 0x0D }));
        Assert.That(Win32Keys.Find("Ctrl+S"), Is.Zero);
    }

    [TestCase(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [TestCase(new byte[] { 0, 0, 0, 255, 0, 0, 0, 255 }, true)]
    [TestCase(new byte[] { 0, 0, 0, 255, 1, 0, 0, 255 }, false)]
    public void IsBlack_IgnoresTheAlphaChannel(byte[] pixels, bool expected)
    {
        Assert.That(Win32WindowCapture.IsBlack(pixels), Is.EqualTo(expected));
    }

    [TestCase(null, "")]
    [TestCase("plain", "plain")]
    [TestCase("", "\"\"")]
    [TestCase("hello world", "\"hello world\"")]
    [TestCase("a\tb", "\"a\tb\"")]
    [TestCase("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [TestCase(@"a\""b", @"""a\\\""b""")]
    [TestCase(@"C:\Program Files\", @"""C:\Program Files\\""")]
    [TestCase(@"two slashes\\", @"""two slashes\\\\""")]
    public void BuildCommandLine_QuotesWhatWindowsWouldSplit(string? argument, string expected)
    {
        var line = Win32CommandLine.Build(@"C:\Demo App\demo.exe", argument is null ? null : [argument, "end"]);

        Assert.That(line, Is.EqualTo(@"""C:\Demo App\demo.exe""" + (argument is null ? "" : $" {expected} end")));
    }

    [Test]
    [Explicit("Takes pictures of windows on the visible desktop.")]
    public void TryCaptureClientBgrx_CapturesAVisibleWindow()
    {
        if (!GraphicsCaptureSession.IsSupported())
        {
            Assert.Pass("Windows Graphics Capture is not supported in this session.");
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddWhippoorwillWindows();
        using var provider = services.BuildServiceProvider();
        var windows = provider.GetRequiredService<IWindowCatalog>().Enumerate()
            .Where(item => !item.Minimized && item.Width >= 200 && item.Height >= 200)
            .ToArray();
        if (windows.Length == 0)
        {
            Assert.Pass("No window is open.");
        }

        // A user window can close during capture.
        using var subject = new Win32GraphicsCapture();
        var (target, pixels) = windows
            .Take(3)
            .Select(item => (item, subject.TryCaptureClientBgrx(item.Handle, item.Width, item.Height)))
            .FirstOrDefault(capture => capture.Item2 is not null);

        Assert.That(pixels, Is.Not.Null);
        using var scope = Assert.EnterMultipleScope();
        Assert.That(pixels, Has.Length.EqualTo(target.Width * target.Height * 4));
        Assert.That(Win32WindowCapture.IsBlack(pixels), Is.False);
    }

    [TestCase(100, 100, 100)]
    [TestCase(101, 100, 107)]
    [TestCase(250, 100, 254)]
    [TestCase(100, 250, 103)]
    public void FindRefresh_ReturnsTheNextOne(long earliest, long known, long expected)
    {
        Assert.That(Win32LayeredOverlay.FindRefresh(earliest, known, period: 7), Is.EqualTo(expected));
    }
}
