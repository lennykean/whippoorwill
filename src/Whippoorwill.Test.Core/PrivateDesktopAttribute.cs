using System;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;

using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using NUnit.Framework.Internal.Commands;

namespace Whippoorwill.Test.Core;

/// <summary>Runs a test on a dedicated thread and hidden desktop.</summary>
/// <param name="shared">Optional desktop name for tests that reuse a browser process.</param>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class PrivateDesktopAttribute(string? shared = null) : Attribute, IWrapSetUpTearDown
{
    private const uint AllDesktopRights = 0x01FF;

    public TestCommand Wrap(TestCommand command)
    {
        return new PrivateDesktopCommand(command, GetName(shared ?? Guid.NewGuid().ToString("N")));
    }

    /// <summary>Scopes shared desktop names to the current test process.</summary>
    internal static string GetName(string desktop)
    {
        return $"whippoorwill-{Environment.ProcessId}-{desktop}";
    }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode)]
    private static extern nint CreateDesktop(
        string name,
        nint device,
        nint deviceMode,
        uint flags,
        uint access,
        nint security);

    [DllImport("user32.dll")]
    private static extern bool SetThreadDesktop(nint desktop);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(nint desktop);

    private sealed class PrivateDesktopCommand(TestCommand test, string name) : DelegatingTestCommand(test)
    {
        public override TestResult Execute(TestExecutionContext context)
        {
            var desktop = CreateDesktop(name, 0, 0, 0, AllDesktopRights, 0);
            if (desktop == 0)
            {
                Assert.Ignore("a private test desktop could not be created");
            }

            ExceptionDispatchInfo? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    Assert.That(SetThreadDesktop(desktop), Is.True);
                    context.CurrentResult = innerCommand.Execute(context);
                }
                catch (Exception e)
                {
                    failure = ExceptionDispatchInfo.Capture(e);
                }
            })
            {
                IsBackground = true
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            var finished = thread.Join(TimeSpan.FromSeconds(20));
            CloseDesktop(desktop);

            Assert.That(finished, Is.True, "the test did not finish within 20 seconds");
            failure?.Throw();
            return context.CurrentResult;
        }
    }
}
