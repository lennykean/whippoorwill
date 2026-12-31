using System;
using System.Drawing;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

using NUnit.Framework;

using SkiaSharp;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
[NonParallelizable]
public sealed class ViewTests
{
    [Test]
    [PrivateDesktop]
    public void InspectRegion_EnlargesPartsOfAPicture_DownToTheRightCell()
    {
        using var desktop = new RealDesktop();
        var check = CreateToggle(30, 30);
        var form = desktop.Show(check);
        desktop.Show();

        var look = desktop.Call(form, "get_window_state");
        var part = Inspect(look, """{"region":{"x":10,"y":20,"width":101,"height":101},"grid":5,"scale":2}""");
        var zoom = Inspect(part, """{"cells":"B2:C3","grid":4}""");
        var edge = Inspect(part, """{"cells":"E5","grid":0}""");
        var click = desktop.Call("click", $$"""{"screenshot_id":"{{zoom.FindScreenshotId()}}","cell":"A2"}""");

        using var image = SKBitmap.Decode(part.Png);
        using var scope = Assert.EnterMultipleScope();
        Assert.That(image.Width, Is.EqualTo(28 + 202));
        Assert.That(part.Text, Does.EndWith("showing 101x101 of its pixels from 10,20, scaled by 2"));
        Assert.That(zoom.Text, Does.Contain("showing 40x40 of its pixels from 30,40"));
        Assert.That(edge.Text, Does.Contain("showing 21x21 of its pixels from 90,100"));
        Assert.That(click.Text, Is.EqualTo("sent"));
        Assert.That(check.Checked, Is.True);

        ToolResult Inspect(ToolResult picture, string arguments)
        {
            var request = JsonNode.Parse(arguments)!;
            request["screenshot_id"] = picture.FindScreenshotId();
            return desktop.Call("inspect_region", request.ToJsonString());
        }
    }

    [Test]
    [PrivateDesktop]
    public void Click_NeedsAnUnchangedWindow_OnlyWithAPicture()
    {
        using var desktop = new RealDesktop();
        var check = CreateToggle(20, 20);
        var clicks = 0;
        check.Click += (_, _) => clicks++;
        var form = desktop.Show(check);
        var look = desktop.Call(form, "get_window_state");
        form.Text = "After change";
        Application.DoEvents();

        var aimed = desktop.Call(form, "click", $$"""{"screenshot_id":"{{look.FindScreenshotId()}}","x":40,"y":40}""");
        var indexed = desktop.Call(form, "click", $$"""{"element_index":{{look.FindIndex("CheckBox")}}}""");
        var direct = desktop.Call(form, "click", """{"x":40,"y":40}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(
            new[] { aimed.Error, indexed.Error, direct.Error },
            Is.EqualTo(new[] { ToolErrors.WindowChanged, null, null }));
        Assert.That(clicks, Is.EqualTo(2));
    }

    [Test]
    [PrivateDesktop]
    public void GetWindowState_ReportsTextAndCheckStates_ButNoPasswords()
    {
        using var desktop = new RealDesktop();
        var form = desktop.Show(
            new CheckBox { Text = "On", Checked = true, FlatStyle = FlatStyle.System },
            new CheckBox { Text = "Off", Top = 40, FlatStyle = FlatStyle.System },
            new TextBox { Name = "city", Text = "Bern", Top = 80 },
            new TextBox { Name = "secret", Text = "hunter2", Top = 120, UseSystemPasswordChar = true });

        var look = desktop.Call(form, "get_window_state");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(look.FindLine("CheckBox \"On\""), Does.Contain("\"On\" on @"));
        Assert.That(look.FindLine("CheckBox \"Off\""), Does.Contain("\"Off\" off @"));
        Assert.That(look.FindLine("Edit #\"city\""), Does.Contain("=\"Bern\""));
        Assert.That(look.FindLine("Edit #\"secret\""), Does.Not.Contain("="));
        Assert.That(look.Text, Does.Not.Contain("hunter2"));
    }

    [Test]
    [PrivateDesktop]
    public void GetWindowState_KeepsTheLastLook_WhenItsGridIsTooDense()
    {
        using var desktop = new RealDesktop();
        var form = desktop.Show(CreateToggle(20, 20));
        var look = desktop.Call(form, "get_window_state", """{"grid":4}""");

        var dense = desktop.Call(form, "get_window_state", """{"grid":26}""");
        var click = desktop.Call("click", $$"""{"screenshot_id":"{{look.FindScreenshotId()}}","cell":"A1"}""");

        Assert.That(new[] { dense.Error, click.Error }, Is.EqualTo(new[] { ToolErrors.GridTooDense, null }));
    }

    [Test]
    [PrivateDesktop]
    public void CaptureClientArea_Returns_WhenTheWindowIsBusy()
    {
        using var desktop = new RealDesktop();
        var form = desktop.Show();
        var window = desktop.Get<IWindowCatalog>().Find(form.Handle)!;

        var capture = Task.Run(() => desktop.Get<IScreenCapture>().CaptureClientArea(window));

        // The owning thread cannot process messages while it spins.
        Assert.That(SpinWait.SpinUntil(() => capture.IsCompleted, TimeSpan.FromSeconds(10)), Is.True);
    }

    [Test]
    [PrivateDesktop]
    public void Batch_FillsAForm_AndShowsTheResult()
    {
        using var desktop = new RealDesktop();
        var first = new TextBox { Bounds = new Rectangle(20, 20, 200, 28) };
        var second = new TextBox { Bounds = new Rectangle(20, 70, 200, 28) };
        var form = desktop.Show(first, second);

        var batch = desktop.Call(
            form,
            "batch",
            """
            {
              "steps": [
                { "tool": "click", "arguments": { "x": 50, "y": 30 } },
                { "tool": "type_text", "arguments": { "text": "33761140" } },
                { "tool": "type_text", "arguments": { "x": 50, "y": 80, "text": "98374" } },
                { "tool": "inspect_region", "arguments": { "grid": 0 } }
              ]
            }
            """);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(batch.Text, Does.Match(@"^4 of 4 steps done\nstep 4 \(inspect_region\): screenshot \w+ of "));
        Assert.That(batch.Png, Is.Not.Empty);
        Assert.That((first.Text, second.Text), Is.EqualTo(("33761140", "98374")));
    }

    [Test]
    [PrivateDesktop]
    public void Batch_AimsWithOnePicture_EvenIfItsInputChangesTheTitle()
    {
        using var desktop = new RealDesktop(pumpDuringDelays: true);
        var left = CreateToggle(10, 10);
        var right = CreateToggle(170, 10);
        var form = desktop.Show(left, right);
        left.CheckedChanged += (_, _) => form.Text = "Updated title";
        var id = desktop.Call(form, "get_window_state", """{"grid":4}""").FindScreenshotId();

        var batch = desktop.Call(
            "batch",
            """
            {
              "steps": [
                { "tool": "click", "arguments": { "screenshot_id": "seen", "cell": "A1" }, "delay_ms": 1 },
                { "tool": "click", "arguments": { "screenshot_id": "seen", "cell": "C1" } }
              ]
            }
            """.Replace("seen", id, StringComparison.Ordinal));
        var afterwards = desktop.Call("click", $$"""{"screenshot_id":"{{id}}","cell":"A1"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(batch.Text, Is.EqualTo("2 of 2 steps done"));
        Assert.That((left.Checked, right.Checked, form.Text), Is.EqualTo((true, true, "Updated title")));
        Assert.That(afterwards.Error, Is.EqualTo(ToolErrors.StaleScreenshot));
    }

    private static CheckBox CreateToggle(int left, int top)
    {
        return new CheckBox
        {
            Text = "Sample toggle",
            FlatStyle = FlatStyle.System,
            Bounds = new Rectangle(left, top, 120, 50)
        };
    }
}
