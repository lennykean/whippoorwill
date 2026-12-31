using System.Collections.Generic;
using System.Windows.Forms;

namespace Whippoorwill.Test.Core;

/// <summary>Records input delivered to a test window.</summary>
internal sealed class RecordingForm : Form
{
    private const int LeftButtonDown = 0x0201;
    private const int LeftButtonUp = 0x0202;

    internal List<string> Input { get; } = [];

    /// <summary>Reports button and modifier state from left-button messages.</summary>
    internal List<int> HeldKeys { get; } = [];

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Input.Add($"Move {e.X},{e.Y}");
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Input.Add($"Down {e.Button} {e.Clicks}");
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        Input.Add($"Up {e.Button} {e.X},{e.Y}");
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Input.Add($"Wheel {e.Delta}");
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        Input.Add($"Key {e.KeyChar}");
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is LeftButtonDown or LeftButtonUp)
        {
            HeldKeys.Add((int)m.WParam);
        }

        base.WndProc(ref m);
    }
}
