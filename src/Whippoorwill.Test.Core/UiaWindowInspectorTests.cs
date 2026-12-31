using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Windows;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class UiaWindowInspectorTests
{
    [TestCase("Pane", 10, 2, false, true)]
    [TestCase("Pane", 2, 2, false, false)]
    [TestCase("Pane", 10, 1, false, false)]
    [TestCase("Pane", 10, 2, true, false)]
    [TestCase("Document", 10, 2, false, false)]
    public void ShouldRetryPage_RespectsTheRequestedLimits(
        string role, int maxControls, int maxDepth, bool cutOff, bool expected)
    {
        var root = new ControlInfo(0, 0, "Window", "", "", true, false, null, null, null, null);
        var child = root with { Index = 1, Depth = 1, Role = role };
        var result = new InspectedControls([root, child], cutOff, IsVisibleOnly: true);
        var options = new InspectionOptions(maxControls, maxDepth, 100, IncludeHidden: false);

        Assert.That(UiaWindowInspector.ShouldRetryPage(result, options), Is.EqualTo(expected));
    }

    [Test]
    public void ShouldRetryPage_WaitsWhileAShallowerBranchCanStillAddTheDocument()
    {
        var root = new ControlInfo(0, 0, "Window", "", "", true, false, null, null, null, null);
        var result = new InspectedControls(
            [
                root,
                root with { Index = 1, Depth = 1, Role = "ToolBar" },
                root with { Index = 2, Depth = 2, Role = "Button" },
                root with { Index = 3, Depth = 1, Role = "Pane" }
            ],
            IsVisibleOnly: true);
        var options = new InspectionOptions(10, 2, 100, IncludeHidden: false);

        Assert.That(UiaWindowInspector.ShouldRetryPage(result, options), Is.True);
    }

    [TestCase(10, 0)]
    [TestCase(1, 10)]
    public void ShouldRetryPage_StopsAfterTheFirstReadIfOnlyTheRootCanFit(int maxControls, int maxDepth)
    {
        var options = new InspectionOptions(maxControls, maxDepth, 100, IncludeHidden: false);

        Assert.That(UiaWindowInspector.ShouldRetryPage(null, options), Is.False);
    }
}
