using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Core.Tools;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class ControlOutlineTests
{
    private static readonly ControlInfo[] Controls =
    [
        Create(0, 0, "Window", "Demo"),
        Create(1, 1, "CheckBox", "Say \"hi\"") with { ToggleState = "On" },
        Create(2, 1, "Edit", "City") with { Value = "Bern\nZug", Enabled = false },
        Create(3, 2, "Button", string.Empty) with { AutomationId = "close" },
        Create(4, 1, "Text", "Below") with { Offscreen = true },
        Create(5, 1, "Pane", string.Empty) with { AutomationId = "4711" },
        Create(6, 2, "RadioButton", "Weekly") with { Selected = true, AutomationId = "weekly" },
        Create(7, 1, "Pane", string.Empty) with { AutomationId = "sidebar", Bounds = null },
        Create(8, 1, "TitleBar", "Demo") with { Bounds = new PixelRect(0, -30, 100, 30) },
        Create(9, 1, "MenuItem", "File") with { Bounds = new PixelRect(0, -20, 20, 20) }
    ];

    [Test]
    public void Write_KeepsWhatCanBeSeen_AndCountsTheRest()
    {
        Assert.That(Write(all: false), Is.EqualTo(
            """
            0 Window "Demo" @5,5
              1 CheckBox "Say \"hi\"" on @5,5
              2 Edit "City" ="Bern\nZug" disabled @5,5
                3 Button #"close" @5,5
              6 RadioButton "Weekly" selected @5,5
              7 Pane #"sidebar"
              9 MenuItem "File" @10,-10
            1 more are out of view: scroll to them, or pass all_controls.
            """.ReplaceLineEndings("\n")));
    }

    [Test]
    public void Write_KeepsEverything_WhenAskedTo()
    {
        Assert.That(Write(all: true), Does.Contain("\n  4 Text \"Below\" offscreen @5,5\n").And.Not.Contain("more"));
    }

    [Test]
    public void Write_SaysWhenItIsCutOff()
    {
        using var scope = Assert.EnterMultipleScope();
        Assert.That(Write(all: false, isCutOff: true), Does.EndWith("Pass all_controls, or use the picture."));
        Assert.That(Write(all: true, isCutOff: true), Does.EndWith("the window has more controls."));
    }

    private static ControlInfo Create(int index, int depth, string role, string name)
    {
        return new ControlInfo(
            index, depth, role, name, string.Empty, true, false, new PixelRect(0, 0, 10, 10), null, null, null);
    }

    private static string Write(bool all, bool isCutOff = false)
    {
        return string.Join('\n', ControlOutline.Write(new InspectedControls(Controls, isCutOff), all));
    }
}
