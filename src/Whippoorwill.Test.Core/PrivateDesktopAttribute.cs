using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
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
    private const int ReportedSteps = 10;

    [ThreadStatic]
    private static Action<string>? _report;

    [ThreadStatic]
    private static Stopwatch? _clock;

    public TestCommand Wrap(TestCommand command)
    {
        return new PrivateDesktopCommand(command, GetName(shared ?? Guid.NewGuid().ToString("N")));
    }

    /// <summary>Scopes shared desktop names to the current test process.</summary>
    internal static string GetName(string desktop)
    {
        return $"whippoorwill-{Environment.ProcessId}-{desktop}";
    }

    /// <summary>Notes what the test does next, to explain a timeout.</summary>
    internal static void Report(string step)
    {
        _report?.Invoke(step);
    }

    /// <summary>Runs a step that has a limit of its own, such as the start of a browser.</summary>
    internal static T RunUntimed<T>(Func<T> step)
    {
        if (_clock is not { } clock)
        {
            return step();
        }

        lock (clock)
        {
            clock.Stop();
        }

        try
        {
            return step();
        }
        finally
        {
            lock (clock)
            {
                clock.Start();
            }
        }
    }

    /// <summary>Runs an action on a dedicated thread and hidden desktop.</summary>
    internal static void Run(string name, TimeSpan limit, Action action)
    {
        var desktop = CreateDesktop(name, 0, 0, 0, AllDesktopRights, 0);
        if (desktop == 0)
        {
            Assert.Ignore("a private test desktop could not be created");
        }

        ExceptionDispatchInfo? failure = null;
        var steps = new ConcurrentQueue<string>();
        var started = Stopwatch.GetTimestamp();
        var clock = Stopwatch.StartNew();
        var thread = new Thread(() =>
        {
            _clock = clock;
            string? last = null;
            _report = step =>
            {
                // Polling repeats the same step.
                if (step != last)
                {
                    steps.Enqueue($"{Stopwatch.GetElapsedTime(started).TotalSeconds:0.0} s: {step}");
                    last = step;
                }
            };
            try
            {
                Assert.That(SetThreadDesktop(desktop), Is.True);
                action();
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
        bool finished;
        do
        {
            finished = thread.Join(50);
        }
        while (!finished && !IsOver());

        CloseDesktop(desktop);

        Assert.That(
            finished,
            Is.True,
            () => $"the test did not finish within {limit.TotalSeconds} seconds. Its last steps:\n" +
                string.Join('\n', steps.TakeLast(ReportedSteps)));
        failure?.Throw();

        bool IsOver()
        {
            lock (clock)
            {
                return clock.Elapsed >= limit;
            }
        }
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
            Run(name, TimeSpan.FromSeconds(20), () => context.CurrentResult = innerCommand.Execute(context));
            return context.CurrentResult;
        }
    }
}
