using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class WindowControllerTests
{
    [TestCase(false, false, ToolErrors.WindowUnresponsive, 0)]
    [TestCase(true, false, ToolErrors.WindowControlFailed, 1)]
    [TestCase(true, true, null, 1)]
    public void Apply_SaysWhetherTheWindowIsMinimized(bool answers, bool obeys, string? expected, int calls)
    {
        var win32 = new Mock<IWin32Platform>();
        win32.Setup(x => x.IsWindowAnswering(100)).Returns(answers);
        win32.Setup(x => x.IsWindowMinimized(100)).Returns(obeys);
        var subject = new WindowController(win32.Object, new NullTraceSink());
        var request = new WindowControlRequest(WindowStateAction.Minimize, null, null, null, null);
        string? error = null;

        try
        {
            subject.Apply(FakeWin32.Window, request);
        }
        catch (ToolException e)
        {
            error = e.Error;
        }

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(expected));
        win32.Verify(x => x.ShowWindowNoActivate(100, true), Times.Exactly(calls));
    }
}
