using System.Linq;
using System.Threading.Tasks;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class ListWindowsTests
{
    [Test]
    public async Task ListWindows_DescribesEveryWindowInALine()
    {
        using var desktop = CreateDesktop();

        var result = await desktop.CallAsync("list_windows", "{}").ConfigureAwait(false);

        Assert.That(result.Text, Is.EqualTo(
            """
            1 notepad "One\n2 fake \"Two\"" in front
            3 notepad "Save as" dialog of 1
            4 notepad menu of 3
            5 ? "Three" minimized
            """.ReplaceLineEndings("\n")));
    }

    [TestCase("NOTEPAD", "1 ,3 ,4 ")]
    [TestCase("notepad.exe", "1 ,3 ,4 ")]
    [TestCase("missing", "no")]
    public async Task ListWindows_KeepsThoseOfTheApp(string app, string expected)
    {
        using var desktop = CreateDesktop();

        var result = await desktop.CallAsync("list_windows", $$"""{"app":"{{app}}"}""").ConfigureAwait(false);

        Assert.That(result.Text.Split('\n').Select(line => line[..2]), Is.EqualTo(expected.Split(',')));
    }

    private static FakeDesktop CreateDesktop()
    {
        return new FakeDesktop(
            FakeDesktop.CreateWindow(1, "notepad", "One\n2 fake \"Two\"") with { Foreground = true },
            FakeDesktop.CreateWindow(3, "notepad", "Save as") with { Kind = WindowKind.Dialog, Owner = 1 },
            FakeDesktop.CreateWindow(4, "notepad", string.Empty) with { Kind = WindowKind.Menu, Owner = 3 },
            FakeDesktop.CreateWindow(5, "none", "Three") with { App = null, Minimized = true });
    }
}
