using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

using Moq;

using NUnit.Framework;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows;

namespace Whippoorwill.Test.Core;

[TestFixture]
[NonParallelizable]
public sealed class WindowTests
{
    [Test]
    [PrivateDesktop]
    public void ManageWindow_RestoresMovesAndMinimizes_WithoutBringingItToTheFront()
    {
        using var desktop = new RealDesktop();
        var target = desktop.Show();
        var active = desktop.Show();
        target.WindowState = FormWindowState.Minimized;
        active.Activate();
        Application.DoEvents();

        var whileMinimized = desktop.Call(target, "manage_window", """{"width":420}""");
        var restored = desktop.Call(
            target, "manage_window", """{"state":"restore","left":120,"top":140,"width":420,"height":300}""");
        var (bounds, state) = (target.Bounds, target.WindowState);
        var minimized = desktop.Call(target, "manage_window", """{"state":"minimize"}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(whileMinimized.Error, Is.EqualTo(ToolErrors.WindowUnavailable));
        Assert.That(restored.Text, Is.EqualTo("now at 120,140 with 420x300"));
        Assert.That((bounds, state), Is.EqualTo((new Rectangle(120, 140, 420, 300), FormWindowState.Normal)));
        Assert.That(minimized.Text, Is.EqualTo("done"));
        Assert.That(target.WindowState, Is.EqualTo(FormWindowState.Minimized));
        Assert.That(Form.ActiveForm, Is.Not.SameAs(target));
    }

    [Test]
    [PrivateDesktop]
    public void ListWindows_FindsAPopup_ThatCanBeInspectedAndClicked()
    {
        using var desktop = new RealDesktop();
        var host = desktop.Show();
        using var popup = new RecordingForm
        {
            Owner = host,
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(120, 120, 200, 120)
        };
        popup.Show();
        Application.DoEvents();
        popup.Input.Clear();

        var windows = desktop.Call("list_windows", "{}");
        var picture = desktop.Call(popup, "inspect_region", """{"grid":4}""");
        var click = desktop.Call(popup, "click", """{"x":100,"y":60}""");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(windows.Text, Does.Match($"(?m)^{popup.Handle} [^\"]+ popup of {host.Handle}( in front)?$"));
        Assert.That(windows.Text, Does.Match($"(?m)^{host.Handle} \\S+ \"Fixture\"( in front)?$"));
        Assert.That(picture.Png, Is.Not.Empty);
        Assert.That(click.Text, Is.EqualTo("sent"));
        Assert.That(popup.Input, Does.Contain("Down Left 1"));
    }

    [Test]
    [PrivateDesktop]
    public void LayeredOverlay_LetsClicksThrough()
    {
        using var desktop = new RealDesktop();
        var win32 = desktop.Get<IWin32Platform>();
        var target = desktop.Show();
        var center = target.PointToScreen(new Point(160, 120));
        using var overlay = win32.CreateLayeredOverlay(320, 160)!;
        var pixels = new byte[320 * 160 * 4];
        Array.Fill<byte>(pixels, 255);
        Marshal.Copy(pixels, 0, overlay.Pixels, pixels.Length);

        var place = new PixelPoint(center.X - 160, center.Y - 80);
        var shown = overlay.Present(new PixelRect(0, 0, 320, 160), place, 255) && overlay.BringToFront();
        Application.DoEvents();
        var hit = win32.WindowFromPoint(new PixelPoint(center.X, center.Y));

        using var scope = Assert.EnterMultipleScope();
        Assert.That(shown, Is.True);
        Assert.That(win32.GetRootAncestor(hit), Is.EqualTo(target.Handle));
    }

    [Test]
    [PrivateDesktop]
    public void IsInFront_FollowsOwnership()
    {
        using var desktop = new RealDesktop();
        var real = desktop.Get<IWin32Platform>();
        nint foreground = 0;
        var win32 = new Mock<IWin32Platform>();
        win32.Setup(x => x.GetForegroundWindow()).Returns(() => foreground);
        win32.Setup(x => x.GetRootAncestor(It.IsAny<nint>())).Returns((nint window) => real.GetRootAncestor(window));
        win32.Setup(x => x.GetOwnerWindow(It.IsAny<nint>())).Returns((nint window) => real.GetOwnerWindow(window));

        var edit = new TextBox();
        var otherEdit = new TextBox();
        var dialogEdit = new TextBox();
        var target = desktop.Show(edit);
        var other = desktop.Show(otherEdit);
        var dialog = desktop.Show(new Form { Owner = target }, dialogEdit);
        var nested = desktop.Show(new Form { Owner = dialog });
        var unrelated = desktop.Show(new Form { Owner = other });

        using var scope = Assert.EnterMultipleScope();
        Assert.That(new Control[] { target, edit, dialog, dialogEdit, nested }.Select(IsTargetInFront), Is.All.True);
        Assert.That(new Control[] { other, otherEdit, unrelated }.Select(IsTargetInFront), Is.All.False);
        foreground = 0;
        Assert.That(win32.Object.IsInFront(target.Handle), Is.False);

        bool IsTargetInFront(Control focused)
        {
            foreground = focused.Handle;
            return win32.Object.IsInFront(target.Handle);
        }
    }
}
