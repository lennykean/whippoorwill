using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class LaunchAppHandlerTests
{
    private FakeDesktop _desktop = null!;
    private Mock<IAppLauncher> _launcher = null!;

    [SetUp]
    public void SetUp()
    {
        _desktop = new FakeDesktop();
        _launcher = Mock.Get(_desktop.Get<IAppLauncher>());
    }

    [TearDown]
    public void TearDown()
    {
        _desktop.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_ReturnsTheProcessAndItsWindow()
    {
        var window = FakeDesktop.CreateWindow(10, "a", "A");
        _launcher
            .Setup(x => x.LaunchAsync("a", new[] { "b\tc", "d e.txt" }, 500, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LaunchedApp(7, "a.exe", window, ForegroundChanged: true));

        var result = await ExecuteAsync("""{"app":"a","arguments":["b\tc","d e.txt"],"wait_for_window_ms":500}""")
            .ConfigureAwait(false);

        Assert.That(
            result.Text,
            Is.EqualTo("started a.exe as process 7\n10 a \"A\"\nAnother window came to the front."));
    }

    [Test]
    public async Task ExecuteAsync_WaitsAsLongAsAdvertised_WhenNoWaitIsGiven()
    {
        var advertised = _desktop.Get<IComputerUseEngine>().Tools.Single(tool => tool.Name == "launch_app")
            .InputSchema.GetProperty("properties")
            .GetProperty("wait_for_window_ms").GetProperty("default").GetInt32();
        _launcher.Setup(x => x.LaunchAsync("notepad", null, advertised, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ToolException(ToolErrors.LaunchFailed));

        var result = await ExecuteAsync("""{"app":"notepad"}""").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.LaunchFailed));
    }

    [TestCase("""{"app":null}""")]
    [TestCase("""{"app":"notepad","wait_for_window_ms":-1}""")]
    [TestCase("""{"app":"notepad","wait_for_window_ms":10001}""")]
    [TestCase("""{"app":"note\npad"}""")]
    [TestCase("""{"app":"note\tpad"}""")]
    [TestCase("""{"app":"note\u0000pad"}""")]
    [TestCase("""{"app":"notepad","arguments":["ok","bad\narg"]}""")]
    [TestCase("""{"app":"notepad","arguments":["bad\rarg"]}""")]
    [TestCase("""{"app":"notepad","arguments":["bad\u0000arg"]}""")]
    [TestCase("""{"app":"notepad","arguments":[null]}""")]
    public async Task ExecuteAsync_ReturnsInvalidArguments_WhenTheRequestIsWrong(string arguments)
    {
        var result = await ExecuteAsync(arguments).ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.InvalidArguments));
    }

    [TestCase(261, 1)]
    [TestCase(1, 2049)]
    public async Task ExecuteAsync_ReturnsInvalidArguments_WhenTheRequestIsTooLong(int name, int length)
    {
        var request = JsonSerializer.Serialize(new
        {
            app = new string('a', name),
            arguments = new[] { new string('x', length) }
        });

        var result = await ExecuteAsync(request).ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.InvalidArguments));
    }

    private ValueTask<ToolResult> ExecuteAsync(string arguments)
    {
        return _desktop.CallAsync("launch_app", arguments);
    }
}
