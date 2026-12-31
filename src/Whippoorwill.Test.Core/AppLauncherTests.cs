using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class AppLauncherTests
{
    private static readonly string Notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");

    private Mock<IWin32Platform> _win32 = null!;
    private Mock<IWindowCatalog> _catalog = null!;
    private int _waits;
    private AppLauncher _subject = null!;

    [SetUp]
    public void SetUp()
    {
        _win32 = new Mock<IWin32Platform>();
        _catalog = new Mock<IWindowCatalog>();
        _catalog.Setup(x => x.Enumerate()).Returns([]);
        _waits = 0;
        _subject = new AppLauncher(
            _win32.Object,
            _catalog.Object,
            new InstantClock(() => _waits++),
            new NullTraceSink());
        SetUpStart(Environment.ProcessId);
    }

    [TestCase("notepad")]
    [TestCase("notepad.exe")]
    [TestCase(" NotePad ")]
    public void ResolveExecutablePath_FindsAnAppByName(string app)
    {
        var path = AppLauncher.ResolveExecutablePath(app);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(path, Does.EndWith("notepad.exe").IgnoreCase);
        Assert.That(path, Does.Exist);
    }

    [Test]
    public void ResolveExecutablePath_AcceptsAFullPath()
    {
        Assert.That(AppLauncher.ResolveExecutablePath(Notepad), Is.EqualTo(Notepad));
    }

    [Test]
    public void ResolveExecutablePath_ReturnsNull_WhenTheFileIsNoExe()
    {
        var library = typeof(AppLauncher).Assembly.Location;

        Assert.That(AppLauncher.ResolveExecutablePath(library), Is.Null);
    }

    [TestCase("../notepad.exe")]
    [TestCase(@"..\notepad.exe")]
    [TestCase("sub/notepad.exe")]
    [TestCase(@"sub\notepad.exe")]
    [TestCase("C:notepad.exe")]
    [TestCase(@"\Windows\System32\notepad.exe")]
    [TestCase(@"\\attacker\share\evil.exe")]
    [TestCase(@"\\?\C:\Windows\notepad.exe")]
    [TestCase("//attacker/share/evil.exe")]
    [TestCase("whippoorwill-nonexistent-app-xyz")]
    [TestCase("")]
    [TestCase("   ")]
    public void ResolveExecutablePath_ReturnsNull_WhenItIsNoAppNameOrLocalPath(string app)
    {
        Assert.That(AppLauncher.ResolveExecutablePath(app), Is.Null);
    }

    [TestCase("whippoorwill-nonexistent-app-xyz", ToolErrors.AppNotFound)]
    [TestCase("cmd", ToolErrors.UnsupportedAction)]
    [TestCase("cmd.exe", ToolErrors.UnsupportedAction)]
    [TestCase("powershell", ToolErrors.UnsupportedAction)]
    [TestCase("powershell.exe", ToolErrors.UnsupportedAction)]
    [TestCase("forfiles", ToolErrors.UnsupportedAction)]
    [TestCase("mshta", ToolErrors.UnsupportedAction)]
    public void LaunchAsync_StartsNothing_WhenTheAppIsMissingOrAShell(string app, string expected)
    {
        var error = Assert.CatchAsync<ToolException>(() => LaunchAsync(app).AsTask());

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error?.Error, Is.EqualTo(expected));
        _win32.VerifyNoOtherCalls();
    }

    [TestCase("OpenConsole")]
    [TestCase("WindowsTerminal")]
    [TestCase("pythonw3.13")]
    public void LaunchAsync_StartsNothing_WhenAWindowsProgramRunsOthers(string name)
    {
        var folder = Directory.CreateTempSubdirectory("whip-launch-");
        try
        {
            var path = Path.Combine(folder.FullName, $"{name}.exe");
            File.Copy(Notepad, path);

            var error = Assert.CatchAsync<ToolException>(() => LaunchAsync(path).AsTask());

            Assert.That(error?.Error, Is.EqualTo(ToolErrors.UnsupportedAction));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public void LaunchAsync_ReturnsLaunchFailed_WhenTheProcessDoesNotStart()
    {
        SetUpStart(null);

        var error = Assert.CatchAsync<ToolException>(() => LaunchAsync(Notepad).AsTask());

        Assert.That(error?.Error, Is.EqualTo(ToolErrors.LaunchFailed));
    }

    [Test]
    public async Task LaunchAsync_ReturnsTheWindow_WhenItOpensDuringTheWait()
    {
        var other = FakeDesktop.CreateWindow(10, "Other", "Other");
        var window = FakeDesktop.CreateWindow(20, "notepad", "Untitled") with { ProcessId = Environment.ProcessId };
        _catalog.SetupSequence(x => x.Enumerate()).Returns([other]).Returns([other, window]);

        var result = await LaunchAsync(Notepad, waitForWindowMs: 500).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(new LaunchedApp(Environment.ProcessId, Notepad, window, false)));
    }

    [Test]
    public async Task LaunchAsync_StopsWaiting_WhenTheProcessHasExited()
    {
        SetUpStart(int.MaxValue);

        var result = await LaunchAsync(Notepad, waitForWindowMs: 1000).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result, Is.EqualTo(new LaunchedApp(int.MaxValue, Notepad, null, false)));
        Assert.That(_waits, Is.EqualTo(1));
    }

    [TestCase(100, false)]
    [TestCase(200, true)]
    [TestCase(0, false)]
    public async Task LaunchAsync_ReportsWhetherTheForegroundChanged(int after, bool expected)
    {
        _win32.SetupSequence(x => x.GetForegroundWindow()).Returns(100).Returns(after);

        var result = await LaunchAsync(Notepad).ConfigureAwait(false);

        Assert.That(result.ForegroundChanged, Is.EqualTo(expected));
    }

    private void SetUpStart(int? processId)
    {
        _win32.Setup(x => x.StartProcessNoActivate(Notepad, new[] { "a b" })).Returns(processId);
    }

    private ValueTask<LaunchedApp> LaunchAsync(string app, int waitForWindowMs = 0)
    {
        return _subject.LaunchAsync(app, ["a b"], waitForWindowMs, CancellationToken.None);
    }
}
