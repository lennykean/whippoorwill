using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

using NUnit.Framework;

using SkiaSharp;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Test.Core;

/// <summary>Tests DPI conversion on the highest-scale display. At 100% logical and physical pixels coincide.</summary>
[TestFixture]
[NonParallelizable]
public sealed partial class ScalingTests
{
    private const int PerMonitorAware = -4;
    private const uint OnlyMove = 0x0001 | 0x0004 | 0x0010;

    private delegate bool MonitorCallback(nint monitor, nint context, ref Area area, nint data);

    [TestCase(-1, TestName = "Input_Arrives_InAProgramThatKnowsNoScaling")]
    [TestCase(-2, TestName = "Input_Arrives_InAProgramThatKnowsOneScaling")]
    [TestCase(-3, TestName = "Input_Arrives_InAProgramThatKnowsTheScalingOfEveryDisplay")]
    [TestCase(PerMonitorAware, TestName = "Input_Arrives_InAModernProgram")]
    [TestCase(-5, TestName = "Input_Arrives_InAProgramThatWindowsDrawsSharper")]
    [PrivateDesktop]
    public void Input_ArrivesWhereItWasAimed(int awareness)
    {
        SetThreadDpiAwarenessContext(awareness);
        using var desktop = new RealDesktop();
        var clicked = new List<string>();
        var places = new[] { new Point(10, 10), new Point(230, 10), new Point(10, 190), new Point(230, 190) };
        var buttons = places
            .Select((place, i) => new Button
            {
                Name = $"Corner {i}",
                Text = $"Corner {i}",
                Bounds = new Rectangle(place, new Size(80, 40))
            })
            .ToArray();
        foreach (var button in buttons)
        {
            button.MouseDown += (_, _) => clicked.Add(button.Name);
        }

        (buttons[^1].Text, buttons[^1].FlatStyle, buttons[^1].BackColor) = (string.Empty, FlatStyle.Flat, Color.Red);
        buttons[^1].AccessibleName = "Corner 3";
        var form = desktop.Show(new RecordingForm(), [.. buttons]);
        MoveToTheMostScaledDisplay(desktop.Get<IWin32Platform>(), form.Handle);
        Application.DoEvents();
        var window = desktop.Get<IWindowCatalog>().Find(form.Handle)!;
        TestContext.Out.WriteLine(
            $"{window.Width}x{window.Height} pixels for a window that calls itself {form.ClientSize}");

        var look = desktop.Call(form, "get_window_state");
        var answers = new List<string>();
        foreach (var button in buttons)
        {
            var name = $"Button \"{button.Name}\"";
            answers.Add(desktop.Call(form, "click", $$"""{"element_index":{{look.FindIndex(name)}}}""").Text);
            var place = look.FindLine(name).Split('@')[1].Split(',');
            answers.Add(desktop.Call(form, "click", $$"""{"x":{{place[0]}},"y":{{place[1]}}}""").Text);
        }

        var (left, right, y) = (window.Width * 4 / 10, window.Width * 6 / 10, window.Height / 2);
        form.Input.Clear();
        answers.Add(desktop.Call(form, "drag", $$"""{"x":{{left}},"y":{{y}},"to_x":{{right}},"to_y":{{y}}}""").Text);

        var red = look.FindLine("Button \"Corner 3\"").Split('@')[1].Split(',').Select(int.Parse).ToArray();
        using var picture = SKBitmap.Decode(look.Png);
        using var scope = Assert.EnterMultipleScope();
        Assert.That(picture.GetPixel(red[0], red[1]), Is.EqualTo(SKColors.Red));
        Assert.That(answers, Is.All.EqualTo("sent"));
        Assert.That(clicked, Is.EqualTo(buttons.SelectMany(button => new[] { button.Name, button.Name })));
        var end = form.Input[^1].Split(' ')[^1].Split(',').Select(int.Parse).ToArray();
        Assert.That(end[0], Is.EqualTo(form.ClientSize.Width * 6 / 10).Within(2));
        Assert.That(end[1], Is.EqualTo(form.ClientSize.Height / 2).Within(2));
    }

    private static void MoveToTheMostScaledDisplay(IWin32Platform win32, nint window)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var displays = new List<(uint Dpi, Rectangle Area)>();
        EnumDisplayMonitors(
            0,
            0,
            (monitor, _, ref area, _) =>
            {
                _ = GetDpiForMonitor(monitor, 0, out var horizontal, out _);
                displays.Add((horizontal, Rectangle.FromLTRB(area.Left, area.Top, area.Right, area.Bottom)));
                return true;
            },
            0);
        var display = displays.MaxBy(display => display.Dpi);
        TestContext.Out.WriteLine($"display scaled to {display.Dpi * 100 / 96} %");
        SetWindowPos(window, 0, display.Area.X + 80, display.Area.Y + 80, 0, 0, OnlyMove);
    }

    [LibraryImport("user32.dll")]
    private static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int kind, out uint horizontal, out uint vertical);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint context, nint clip, MonitorCallback callback, nint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Area
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
