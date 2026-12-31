using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
[NonParallelizable]
public sealed class PointerTests
{
    [TestCase("hover", """{"x":75,"y":120}""", "Move 75,120")]
    [TestCase("click", """{"x":90,"y":100}""", "Move 90,100|Down Left 1|Up Left 90,100")]
    [TestCase(
        "click",
        """{"x":90,"y":100,"click_count":3,"click_interval_ms":80}""",
        "Move 90,100|Down Left 1|Up Left 90,100|Down Left 2|Up Left 90,100|Down Left 1|Up Left 90,100")]
    [TestCase("click", """{"x":9,"y":9,"mouse_button":"right"}""", "Move 9,9|Down Right 1|Up Right 9,9")]
    [TestCase("click", """{"x":9,"y":9,"mouse_button":"middle"}""", "Move 9,9|Down Middle 1|Up Middle 9,9")]
    [TestCase("scroll", """{"x":90,"y":100,"direction":"down","ticks":2}""", "Move 90,100|Wheel -120|Wheel -120")]
    [TestCase("scroll", """{"x":90,"y":100,"direction":"up","ticks":1}""", "Move 90,100|Wheel 120")]
    [PrivateDesktop]
    public void CoveredWindow_GetsTheInput_AndStaysBehind(string tool, string arguments, string expected)
    {
        using var desktop = new RealDesktop();
        var target = desktop.Show(new RecordingForm());
        var cover = desktop.Show();
        cover.Activate();
        Application.DoEvents();
        target.Input.Clear();

        var result = desktop.Call(target, tool, arguments);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Is.EqualTo("sent"));
        Assert.That(target.Input, Is.EqualTo(expected.Split('|')));
        Assert.That(Form.ActiveForm, Is.Not.SameAs(target));
    }

    [Test]
    [PrivateDesktop]
    public void ClickAndDrag_FindTheirPlace_InAWindowThatCountsFromTheRight()
    {
        using var desktop = new RealDesktop();
        using var button = new Button { Text = "Start", Bounds = new Rectangle(10, 10, 80, 40) };
        var form = desktop.Show(new Form { RightToLeft = RightToLeft.Yes, RightToLeftLayout = true }, button);
        var (presses, pulledTo) = (0, 0);
        button.MouseDown += (_, _) => presses++;
        form.MouseUp += (_, e) => pulledTo = e.X;
        var index = desktop.Call(form, "get_window_state").FindIndex("Button \"Start\"");

        var click = desktop.Call(form, "click", $$"""{"element_index":{{index}}}""");
        var drag = desktop.Call(form, "drag", """{"x":200,"y":150,"to_x":80,"to_y":150}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(new[] { click.Text, drag.Text }, Is.All.EqualTo("sent"));
        Assert.That(presses, Is.EqualTo(1));
        Assert.That(pulledTo, Is.EqualTo(form.ClientSize.Width - 80).Within(1));
    }

    [Test]
    [PrivateDesktop]
    public void Drag_PullsFromOnePointToTheOther()
    {
        using var desktop = new RealDesktop();
        var target = desktop.Show(new RecordingForm());

        var result = desktop.Call(target, "drag", """{"x":50,"y":90,"to_x":125,"to_y":140}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Text, Is.EqualTo("sent"));
        Assert.That(target.Input, Does.Contain("Down Left 1").And.Contain("Move 125,140"));
        Assert.That(target.Input[^1], Is.EqualTo("Up Left 125,140"));
    }

    [Test]
    [PrivateDesktop]
    public void Click_NamesTheModifiersAsHeld()
    {
        const int leftButton = 0x1;
        const int shiftAndControl = 0xC;
        using var desktop = new RealDesktop();
        var target = desktop.Show(new RecordingForm());

        desktop.Call(target, "click", """{"x":120,"y":100,"modifiers":["ctrl","shift"]}""");

        Assert.That(target.HeldKeys, Is.EqualTo(new[] { leftButton | shiftAndControl, shiftAndControl }));
    }

    [Test]
    [PrivateDesktop]
    public void Click_ReachesAControlDrawnInsideAGroupBox()
    {
        const int childVisible = 0x50000000;
        const int groupBox = 0x7;
        const int autoCheckBox = 0x3;
        using var desktop = new RealDesktop();
        var form = desktop.Show();

        // Classic dialog controls are siblings of their group box.
        var box = AddButton("Options", groupBox, new Rectangle(10, 10, 200, 100));
        var check = AddButton("Sample toggle", autoCheckBox, new Rectangle(30, 40, 150, 24));
        Application.DoEvents();

        var click = desktop.Call(form, "click", """{"x":40,"y":52}""");
        var toggle = desktop.Call(form, "get_window_state").FindLine("CheckBox \"Sample toggle\"");
        check.DestroyHandle();
        box.DestroyHandle();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(click.Error, Is.Null);
        Assert.That(toggle, Does.Contain("\" on @"));

        NativeWindow AddButton(string caption, int style, Rectangle bounds)
        {
            var button = new NativeWindow();
            button.CreateHandle(new CreateParams
            {
                ClassName = "Button",
                Caption = caption,
                Style = childVisible | style,
                Parent = form.Handle,
                X = bounds.X,
                Y = bounds.Y,
                Width = bounds.Width,
                Height = bounds.Height
            });
            return button;
        }
    }

    [Test]
    [PrivateDesktop]
    public void Click_SendsMouseMessagesToOwnerDrawnButtons()
    {
        using var desktop = new RealDesktop();
        var button = new RecordingButton { FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(40, 40, 140, 50) };
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        var form = desktop.Show(button);

        var result = desktop.Call(form, "click", """{"x":110,"y":65}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.Null);
        Assert.That(clicks, Is.EqualTo(1));
        Assert.That(button.ClickMessages, Is.Zero);
    }

    [Test]
    [PrivateDesktop]
    public void Click_PressesWinFormsButtons_WhenAnotherWindowCoversThem()
    {
        using var desktop = new RealDesktop();
        var button = new Button { Text = "Sample action", Bounds = new Rectangle(40, 20, 140, 30) };
        var check = new CheckBox { Text = "Sample toggle", Bounds = new Rectangle(40, 70, 140, 30) };
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        var form = desktop.Show(button, check);
        using var cover = new CoveringWindow(form.Bounds);

        var press = desktop.Call(form, "click", """{"x":60,"y":35}""");
        var toggle = desktop.Call(form, "click", """{"x":60,"y":85}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(new[] { press.Error, toggle.Error }, Is.All.Null);
        Assert.That(clicks, Is.EqualTo(1));
        Assert.That(check.Checked, Is.True);
    }

    [Test]
    [PrivateDesktop]
    public void ScrollAsync_NeedsAVisiblePoint_InChromium()
    {
        using var desktop = new RealDesktop();
        var target = desktop.Show(new RecordingForm());
        var cover = desktop.Show();
        cover.Width = 160;
        Application.DoEvents();
        var window = desktop.Get<IWindowCatalog>().Find(target.Handle)! with { ClassName = "Chrome_WidgetWin_1" };

        var covered = Assert.Catch<ToolException>(() => Scroll(40))?.Error;
        var before = target.Input.Count(IsWheel);
        Scroll(300);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(covered, Is.EqualTo(ToolErrors.ScrollPointObscured));
        Assert.That((before, target.Input.Count(IsWheel)), Is.EqualTo((0, 1)));

        static bool IsWheel(string name)
        {
            return name.StartsWith("Wheel", StringComparison.Ordinal);
        }

        void Scroll(int x)
        {
            desktop.Get<IPointerDispatcher>()
                .ScrollAsync(new PointerTarget(window, new PixelPoint(x, 80)), 0, 1, CancellationToken.None)
                .AsTask()
                .GetAwaiter()
                .GetResult();
            Application.DoEvents();
        }
    }

    [Test]
    [PrivateDesktop]
    public void ForegroundWindow_TakesInputToo()
    {
        using var desktop = new RealDesktop();
        var target = desktop.Show(new RecordingForm());
        target.Activate();
        Application.DoEvents();
        target.Input.Clear();

        var results = new List<string>
        {
            desktop.Call(target, "click", """{"x":9,"y":9}""").Text,
            desktop.Call(target, "type_text", """{"text":"ab"}""").Text
        };

        using var scope = Assert.EnterMultipleScope();
        Assert.That(results, Is.All.EqualTo("sent"));
        Assert.That(target.Input[^2..], Is.EqualTo(new[] { "Key a", "Key b" }));
    }

    private sealed class RecordingButton : Button
    {
        private const int ClickMessage = 0x00F5;

        internal int ClickMessages { get; private set; }

        protected override void WndProc(ref Message m)
        {
            ClickMessages += m.Msg == ClickMessage ? 1 : 0;
            base.WndProc(ref m);
        }
    }
}
