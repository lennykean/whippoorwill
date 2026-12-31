using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Moq;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Test.Core;

/// <summary>Runs the production tools against windows on a private test desktop.</summary>
internal sealed class RealDesktop : IDisposable
{
    private readonly ServiceProvider _services;
    private readonly List<Form> _forms = [];

    internal RealDesktop(bool pumpDuringDelays = false, IWin32Platform? platform = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new SameThreadClock(pumpDuringDelays));
        services.AddSingleton<TaskScheduler>(new DesktopScheduler());
        if (platform is not null)
        {
            services.AddSingleton(platform);
        }

        services.AddWhippoorwillCore().AddWhippoorwillWindows();
        services.Replace(ServiceDescriptor.Singleton<ICursorOverlay, NoopCursorOverlay>());
        services.Replace(ServiceDescriptor.Singleton<IInputShare, FakeInputShare>());
        _services = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        foreach (var form in _forms)
        {
            form.Dispose();
        }

        _services.Dispose();
    }

    internal T Get<T>()
        where T : notnull
    {
        return _services.GetRequiredService<T>();
    }

    /// <summary>Opens a 320×240 client area and closes the form when the fixture is disposed.</summary>
    internal Form Show(params Control[] content)
    {
        return Show(new Form(), content);
    }

    internal T Show<T>(T form, params Control[] content)
        where T : Form
    {
        _forms.Add(form);
        form.Text = form.Text.Length > 0 ? form.Text : "Fixture";
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(80, 80);
        form.ClientSize = new Size(320, 240);
        form.Controls.AddRange(content);
        form.Show();
        Application.DoEvents();
        return form;
    }

    /// <summary>Adds the form handle to the request and pumps window messages after dispatch.</summary>
    internal ToolResult Call(Form form, string tool, [StringSyntax(StringSyntaxAttribute.Json)] string arguments = "{}")
    {
        return Call(form.Handle, tool, arguments);
    }

    internal ToolResult Call(nint window, string tool, [StringSyntax(StringSyntaxAttribute.Json)] string arguments)
    {
        var request = JsonNode.Parse(arguments)!;
        request["window"] = window.ToInt64();
        return Call(tool, request.ToJsonString());
    }

    internal ToolResult Call(string tool, [StringSyntax(StringSyntaxAttribute.Json)] string arguments)
    {
        PrivateDesktopAttribute.Report($"{tool} {arguments}");
        var result = Get<IComputerUseEngine>()
            .ExecuteAsync(tool, JsonElement.Parse(arguments))
            .AsTask()
            .GetAwaiter()
            .GetResult();
        Application.DoEvents();
        return result;
    }

    /// <summary>Keeps focus queries on the thread attached to the private desktop.</summary>
    private sealed class DesktopScheduler : TaskScheduler
    {
        protected override IEnumerable<Task> GetScheduledTasks() => [];

        protected override void QueueTask(Task task) => TryExecuteTask(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;
    }

    /// <summary>Keeps continuations on the thread that owns the test windows.</summary>
    private sealed class SameThreadClock(bool pump) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (period != Timeout.InfiniteTimeSpan)
            {
                return Mock.Of<ITimer>();
            }

            Thread.Sleep(dueTime);
            if (pump)
            {
                Application.DoEvents();
            }

            callback(state);
            return Mock.Of<ITimer>();
        }
    }
}
