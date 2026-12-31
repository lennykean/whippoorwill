using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

namespace Whippoorwill.Test.Core;

/// <summary>Covers the target from a separate UI thread to simulate another application.</summary>
internal sealed class CoveringWindow : IDisposable
{
    private readonly Thread _thread;
    private Form _form = null!;

    internal CoveringWindow(Rectangle bounds)
    {
        var desktop = GetThreadDesktop(GetCurrentThreadId());
        using var shown = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            if (SetThreadDesktop(desktop))
            {
                _form = new Form { Text = "Cover", StartPosition = FormStartPosition.Manual, Bounds = bounds };
                _form.Shown += (_, _) => shown.Set();
                Application.Run(_form);
            }
        })
        {
            IsBackground = true
        };
        _thread.Start();
        Assert.That(shown.Wait(TimeSpan.FromSeconds(10)), Is.True, "the covering window did not appear");
    }

    public void Dispose()
    {
        _form.Invoke(_form.Close);
        _thread.Join();
    }

    [DllImport("user32.dll")]
    private static extern nint GetThreadDesktop(uint threadId);

    [DllImport("user32.dll")]
    private static extern bool SetThreadDesktop(nint desktop);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
