using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class ClipboardTests
{
    [Test]
    public void PrivateClipboard_KeepsOneTextPerSession()
    {
        var sessions = new SessionContext();
        var subject = new PrivateClipboard(sessions);
        Write("agent-a", "alpha");
        Write("agent-b", "beta");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(Read("agent-a"), Is.EqualTo("alpha"));
        Assert.That(Read("agent-b"), Is.EqualTo("beta"));
        Assert.That(Assert.Catch<ToolException>(() => subject.Read())?.Error, Is.EqualTo(ToolErrors.ClipboardEmpty));

        void Write(string session, string text)
        {
            using var current = sessions.Enter(session);
            subject.Write(text);
        }

        string Read(string session)
        {
            using var current = sessions.Enter(session);
            return subject.Read();
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ClipboardCut_ReportsTheCopy_WhenDeletionStops(bool cancelled)
    {
        using var desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "demo", "Demo"));
        await desktop.CallAsync("click", """{"window":10,"x":2,"y":2}""").ConfigureAwait(false);
        using var cancellation = new CancellationTokenSource();
        Mock.Get(desktop.Get<IKeyboardDispatcher>())
            .Setup(x => x.CutSelectionAsync(It.IsAny<TextTarget>(), It.IsAny<Action<string>>(), cancellation.Token))
            .Callback((TextTarget _, Action<string> save, CancellationToken token) =>
            {
                save("original");
                if (cancelled)
                {
                    cancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                }
            })
            .ThrowsAsync(new ToolException(ToolErrors.WindowChanged));

        var result = await desktop.Get<IComputerUseEngine>()
            .ExecuteAsync("clipboard_cut", JsonElement.Parse("""{"window":10}"""), cancellation.Token)
            .ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Mock.Get(desktop.Get<ISystemClipboard>()).Verify(x => x.WriteText("original"), Times.Once);
        Assert.That(result.Error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(result.Text, Does.Contain("Windows clipboard"));
        Assert.That(result.Text, Does.Not.Contain("original"));
    }

    [TestCase("cut", "private clipboard")]
    [TestCase("clipboard_cut", "Windows clipboard")]
    public async Task Cut_ReportsActivation_WhenDeletionIsUnconfirmed(string tool, string destination)
    {
        using var desktop = new FakeDesktop(FakeDesktop.CreateWindow(10, "demo", "Demo"));
        const string window = """{"window":10}""";
        await desktop.CallAsync("click", """{"window":10,"x":2,"y":2}""").ConfigureAwait(false);
        desktop.ComesToFront = _ => true;
        Mock.Get(desktop.Get<IKeyboardDispatcher>())
            .Setup(x => x.CutSelectionAsync(
                It.IsAny<TextTarget>(), It.IsAny<Action<string>>(), It.IsAny<CancellationToken>()))
            .Callback((TextTarget _, Action<string> save, CancellationToken _) => save("original"))
            .ThrowsAsync(new ToolException(ToolErrors.PartialInput));

        var result = await desktop.CallAsync(tool, window).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(ToolErrors.PartialInput));
        Assert.That(result.Text, Does.Contain(destination).And.Contain("window came to the front"));
        Assert.That(result.Text, Does.Not.Contain("original"));
    }

    [TestCase("copy", 0)]
    [TestCase("clipboard_copy", 1)]
    public async Task Copy_WritesToTheWindowsClipboardOnlyWhenAsked(string tool, int writes)
    {
        using var desktop = new FakeDesktop();
        var clipboard = Mock.Get(desktop.Get<ISystemClipboard>());

        var result = await desktop.CallAsync(tool, """{"text":"note"}""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Is.EqualTo("copied 4 characters"));
        clipboard.Verify(x => x.WriteText("note"), Times.Exactly(writes));
    }
}
