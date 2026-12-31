using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Windows;

namespace Whippoorwill.Test.Core;

[TestFixture]
[NonParallelizable]
public sealed class ElementNumberTests
{
    [Test]
    [PrivateDesktop]
    public void Click_FindsTheElement_WhenItHasMoved()
    {
        using var desktop = new RealDesktop();
        var rows = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown };
        var removed = new List<string>();
        foreach (var name in new[] { "Alpha", "Beta", "Gamma" })
        {
            var row = new Button { Text = name, Size = new Size(200, 32) };
            row.Click += (_, _) =>
            {
                removed.Add(name);
                rows.Controls.Remove(row);
            };
            rows.Controls.Add(row);
        }

        var form = desktop.Show(rows);
        var look = Look(desktop, form);
        var errors = new[] { "Alpha", "Beta" }
            .Select(name => Click(desktop, form, look, $"Button \"{name}\""))
            .ToArray();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(errors, Is.All.Null);
        Assert.That(removed, Is.EqualTo(new[] { "Alpha", "Beta" }));
    }

    [TestCase("rename")]
    [TestCase("remove")]
    [TestCase("disable")]
    [TestCase("hide")]
    [TestCase("scroll away")]
    [PrivateDesktop]
    public void Click_SendsNothing_WhenTheElementIsNoLongerThere(string change)
    {
        using var desktop = new RealDesktop();
        using var toolbar = new Button { Text = "Delete all", Bounds = new Rectangle(20, 20, 160, 32) };
        using var button = new Button { Text = "Save draft", Bounds = new Rectangle(20, 20, 160, 32) };
        using var bottom = new Label { Bounds = new Rectangle(20, 900, 160, 32) };
        using var panel = new Panel { Bounds = new Rectangle(0, 100, 280, 150), AutoScroll = true };
        var clicks = 0;
        toolbar.Click += (_, _) => clicks++;
        button.Click += (_, _) => clicks++;
        panel.Controls.AddRange([button, bottom]);
        var form = desktop.Show(toolbar, panel);
        var look = Look(desktop, form);

        Action apply = change switch
        {
            "rename" => () => button.Text = "Save account",
            "remove" => () => panel.Controls.Remove(button),
            "disable" => () => button.Enabled = false,
            "hide" => button.Hide,
            _ => () => panel.AutoScrollPosition = new Point(0, 100)
        };
        apply();
        Application.DoEvents();
        var error = Click(desktop, form, look, "Button \"Save …\"");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(error, Is.EqualTo(ToolErrors.ElementUnavailable));
        Assert.That(clicks, Is.Zero);
    }

    [Test]
    [PrivateDesktop]
    public void Click_NeedsANewLook_WhenRowsWithTheSameNameMayHaveChanged()
    {
        using var desktop = new RealDesktop();
        var names = new List<string> { "Alpha", "Beta", "Gamma" };
        var deleted = new List<string>();
        var rows = Enumerable.Range(0, 3)
            .Select(row => new Button { Text = "Drop ", Bounds = new Rectangle(20, 20 + (40 * row), 160, 32) })
            .ToArray();

        // Simulate row recycling by shifting names while keeping the same buttons.
        foreach (var (index, row) in rows.Index())
        {
            row.Click += (_, _) =>
            {
                deleted.Add(names[index]);
                names.RemoveAt(index);
            };
        }

        var form = desktop.Show(rows);
        var look = Look(desktop, form);
        var errors = new[] { 0, 1 }.Select(row => Click(desktop, form, look, "Button \"Drop \"", row)).ToArray();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(errors, Is.EqualTo(new[] { null, ToolErrors.ObservationRequired }));
        Assert.That(deleted, Is.EqualTo(new[] { "Alpha" }));
    }

    [Test]
    [PrivateDesktop]
    public void Click_SendsNothing_WhenAnotherRowTookThePlace()
    {
        using var desktop = new RealDesktop();
        using var drop = new Button { Text = "Drop ", Bounds = new Rectangle(20, 220, 160, 32) };
        var files = new List<string> { "a.txt", "b.txt", "c.txt", "d.txt" };

        // A virtualized list can recreate rows while stale elements retain their original names.
        using var list = new ListView
        {
            View = View.List,
            VirtualMode = true,
            VirtualListSize = files.Count,
            Bounds = new Rectangle(20, 20, 240, 180)
        };
        list.RetrieveVirtualItem += (_, e) => e.Item = new ListViewItem(files[e.ItemIndex]);
        drop.Click += (_, _) =>
        {
            files.RemoveAt(0);
            list.VirtualListSize = files.Count;
        };

        var form = desktop.Show(list, drop);
        var look = Look(desktop, form);
        var before = Click(desktop, form, look, "ListItem \"b.txt\"");
        Click(desktop, form, look, "Button \"Drop \"");
        var after = Click(desktop, form, look, "ListItem \"b.txt\"");

        Assert.That(new[] { before, after }, Is.EqualTo(new[] { null, ToolErrors.ElementUnavailable }));
    }

    [Test]
    [PrivateDesktop]
    public void Click_StillFindsAFieldWithoutAName_AfterInput()
    {
        using var desktop = new RealDesktop();
        using var first = new TextBox { Bounds = new Rectangle(20, 20, 160, 32) };
        using var second = new TextBox { Bounds = new Rectangle(20, 60, 160, 32) };

        var form = desktop.Show(first, second);
        var look = Look(desktop, form);
        var errors = new[] { 0, 1 }.Select(field => Click(desktop, form, look, "Edit", field));

        Assert.That(errors, Is.All.Null);
    }

    [Test]
    public void DropLocatorsOfTwins_KeepsThoseOfOtherControls()
    {
        var controls = new List<ControlInfo>
        {
            Create("Button", "Save"),
            Create("Text", "Save"),
            Create("Button", "Drop"),
            Create("Button", "Drop"),
            Create("Edit", string.Empty),
            Create("Edit", string.Empty)
        };

        var kept = UiaWindowInspector.DropLocatorsOfTwins(controls).ConvertAll(control => control.Locator is not null);

        Assert.That(kept, Is.EqualTo(new[] { true, true, false, false, true, true }));

        static ControlInfo Create(string role, string name)
        {
            var locator = Mock.Of<IControlLocator>();
            return new ControlInfo(0, 0, role, name, string.Empty, true, false, null, null, null, locator);
        }
    }

    /// <summary>Truncates displayed names to verify that identity checks use the full name.</summary>
    private static ToolResult Look(RealDesktop desktop, Form form)
    {
        return desktop.Call(form, "get_window_state", """{"include_screenshot":false,"text_limit":5}""");
    }

    private static string? Click(RealDesktop desktop, Form form, ToolResult look, string control, int row = 0)
    {
        return desktop.Call(form, "click", $$"""{"element_index":{{look.FindIndex(control, row)}}}""").Error;
    }
}
