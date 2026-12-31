using System;
using System.Linq;
using System.Threading.Tasks;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class ComputerUseEngineTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private TaskCompletionSource _clickEnd = null!;
    private FakeDesktop _desktop = null!;

    [SetUp]
    public void SetUp()
    {
        _clickEnd = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _desktop = new FakeDesktop(
            FakeDesktop.CreateWindow(10, "Demo", "Demo"),
            FakeDesktop.CreateWindow(20, "Other", "Other"))
        {
            ClickEnd = _clickEnd.Task
        };
    }

    [TearDown]
    public void TearDown()
    {
        _clickEnd.TrySetResult();
        _desktop.Dispose();
    }

    [Test]
    public void Tools_ListsEveryTool()
    {
        string[] expected =
        [
            "launch_app", "list_windows", "get_window_state", "inspect_region", "manage_window", "menu",
            "click", "drag", "scroll", "hover", "type_text", "press_key", "set_value", "copy", "cut", "paste",
            "clipboard_copy", "clipboard_cut", "clipboard_paste", "wait_for", "batch", "barrel_roll"
        ];

        Assert.That(_desktop.Get<IComputerUseEngine>().Tools.Select(tool => tool.Name), Is.EquivalentTo(expected));
    }

    [Test]
    public async Task ExecuteAsync_ReturnsUnknownTool_WhenTheToolDoesNotExist()
    {
        var result = await _desktop.CallAsync("no_such_tool", "{}").ConfigureAwait(false);

        Assert.That(result.Error, Is.EqualTo(ToolErrors.UnknownTool));
    }

    [Test]
    public async Task ExecuteAsync_KeepsTheCursorThere_WhateverTheAgentDoes()
    {
        await _desktop.CallAsync("list_windows", "{}").ConfigureAwait(false);

        Assert.That(_desktop.Cursor.KeptAlive, Is.EqualTo(1));
    }

    [Test]
    public async Task ExecuteAsync_SendsNothing_WhenTheWindowWaitsForADialog()
    {
        _desktop.Enabled = false;

        var result = await _desktop.CallAsync("click", """{"window":10,"x":1,"y":2}""").ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(ToolErrors.WindowUnavailable));
        Assert.That(_desktop.Clicks, Is.Empty);
    }

    [TestCase("click", """{"window":0,"x":1,"y":2}""")]
    [TestCase("hover", """{"window":0,"x":1,"y":2}""")]
    [TestCase("get_window_state", """{"window":0}""")]
    [TestCase("get_window_state", """{"app":"missing"}""")]
    public async Task ExecuteAsync_SaysWhatToDo_WhenTheWindowDoesNotExist(string tool, string arguments)
    {
        var result = await _desktop.CallAsync(tool, arguments).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(result.Error, Is.EqualTo(ToolErrors.WindowNotFound));
        Assert.That(result.Text, Does.StartWith("window_not_found: ").And.Contain("list_windows"));
    }

    [TestCase("""{"window":10}""")]
    [TestCase("""{"window":"10"}""")]
    [TestCase("""{"app":"demo"}""")]
    [TestCase("""{"app":"Demo.exe"}""")]
    public async Task ExecuteAsync_WaitsForTheRunningClick_WhenTheWindowIsTheSame(string arguments)
    {
        var click = ClickAsync();
        var other = _desktop.CallAsync("get_window_state", arguments).AsTask();
        var waited = !other.IsCompleted;
        _clickEnd.SetResult();
        await Task.WhenAll(click, other).WaitAsync(Patience).ConfigureAwait(false);

        using var scope = Assert.EnterMultipleScope();
        Assert.That(waited, Is.True);
        Assert.That((await other.ConfigureAwait(false)).Error, Is.Null);
    }

    [TestCase("get_window_state", """{"window":20}""")]
    [TestCase("list_windows", "{}")]
    [TestCase("wait_for", """{"window":10,"condition":"title_contains","text":"demo"}""")]
    public async Task ExecuteAsync_DoesNotWaitForTheRunningClick_WhenTheToolIsIndependent(string tool, string arguments)
    {
        var click = ClickAsync();
        var other = await _desktop.CallAsync(tool, arguments).AsTask().WaitAsync(Patience).ConfigureAwait(false);
        _clickEnd.SetResult();
        await click.WaitAsync(Patience).ConfigureAwait(false);

        Assert.That(other.Error, Is.Null);
    }

    [Test]
    public async Task Dispose_WaitsForTheRunningClick()
    {
        var click = ClickAsync();
        var dispose = Task.Run(_desktop.Dispose);
        await Task.WhenAny(dispose, Task.Delay(50)).ConfigureAwait(false);
        var waited = !dispose.IsCompleted;
        _clickEnd.SetResult();
        await Task.WhenAll(click, dispose).WaitAsync(Patience).ConfigureAwait(false);

        Assert.That(waited, Is.True);
    }

    private Task<ToolResult> ClickAsync()
    {
        return _desktop.CallAsync("click", """{"window":10,"x":1,"y":1}""").AsTask();
    }
}
