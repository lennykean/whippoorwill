using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class BatchHandler(
    FrameStore frames,
    IWindowCatalog catalog,
    TimeProvider time,
    Lazy<IComputerUseEngine> engine) : IToolHandler
{
    private const int MostSteps = 20;
    private const int LongestPauseMs = 5000;

    /// <summary>Arguments that override the batch's default window.</summary>
    private static readonly string[] WindowArguments = ["window", "app", "screenshot_id"];

    public ToolDefinition Definition { get; } = new(
        "batch",
        "Run up to 20 steps in one call, which saves time. The window counts for every step without one. Prefer " +
        "element_index: such a step fails if its control is gone, while a point hits whatever is there by then. The " +
        "first error ends the batch. End with the step that may open a dialog, or with get_window_state to see the " +
        "result. launch_app, clipboard_* and batch itself cannot be steps.",
        ReadOnly: false,
        ToolArguments<BatchRequest>.Schema)
    {
        // Each step acquires its own turn.
        TakesTurns = false,
        CanBeStep = false
    };

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = Read(arguments);
        var steps = request.Steps.Select(step => Prepare(step, request.Window)).ToArray();
        using var batch = frames.EnterBatch(catalog.Enumerate(), request.StopOnForegroundChange);
        var (done, answers, png) = await RunAsync(batch, steps, request.StopOnNewWindow, cancellationToken)
            .ConfigureAwait(false);
        var cameToFront = await WatchAsync(batch, cancellationToken).ConfigureAwait(false);
        var summary = InputReceipt.Create(cameToFront, $"{done} of {steps.Length} steps done");
        return new ToolResult(string.Join('\n', answers.Prepend(summary.Text)), png);
    }

    private static BatchRequest Read(JsonElement arguments)
    {
        var request = ToolArguments<BatchRequest>.Read(arguments);
        if (request.Steps.Count is 0 or > MostSteps)
        {
            throw new ToolException(ToolErrors.InvalidArguments, $"A batch has 1 to {MostSteps} steps.");
        }

        return request.Steps.All(step => step is { DelayMs: >= 0 and <= LongestPauseMs })
            ? request
            : throw new ToolException(
                ToolErrors.InvalidArguments, $"Every step has a tool, and a delay_ms of 0 to {LongestPauseMs} if any.");
    }

    private static bool LacksWindow(JsonElement schema, JsonObject arguments)
    {
        // For wait_for, a screenshot identifies the region only. The window is still required.
        var isRequired = schema.TryGetProperty("required", out var required) &&
            required.EnumerateArray().Any(name => name.ValueEquals("window"));
        return isRequired
            ? !arguments.ContainsKey("window")
            : schema.GetProperty("properties").TryGetProperty("window", out _) &&
                !WindowArguments.Any(arguments.ContainsKey);
    }

    /// <summary>Runs steps until a failure or a requested stop condition.</summary>
    private async ValueTask<(int Done, List<string> Answers, byte[]? Png)> RunAsync(
        BatchScope batch,
        Step[] steps,
        bool stopOnNewWindow,
        CancellationToken cancellationToken)
    {
        var answers = new List<string>();
        byte[]? png = null;
        foreach (var (index, step) in steps.Index())
        {
            var result = await engine.Value
                .ExecuteAsync(step.Tool, step.Arguments, cancellationToken)
                .ConfigureAwait(false);
            if (result.Error is not null)
            {
                answers.Insert(0, $"step {index + 1} ({step.Tool}) failed with {result.Text}");
                return (index, answers, png);
            }

            png = result.Png ?? png;
            if (result.Text != InputReceipt.Sent)
            {
                answers.Add($"step {index + 1} ({step.Tool}): {result.Text}");
            }

            if (step.Pause > TimeSpan.Zero && index + 1 < steps.Length)
            {
                await Task.Delay(step.Pause, time, cancellationToken).ConfigureAwait(false);
            }

            if (stopOnNewWindow && batch.FindOpened(catalog.Enumerate()) is { Length: > 0 } opened)
            {
                answers.Add("stopped because of a new window:");
                answers.AddRange(opened.Select(window => window.Describe()));
                return (index + 1, answers, png);
            }
        }

        return (steps.Length, answers, png);
    }

    /// <summary>Checks all affected windows in one observation interval.</summary>
    private async ValueTask<bool> WatchAsync(BatchScope batch, CancellationToken cancellationToken)
    {
        var watches = batch.Used.Select(window => catalog.ComesToFrontAsync(window, cancellationToken).AsTask());
        var cameToFront = await Task.WhenAll(watches).ConfigureAwait(false);
        return cameToFront.Contains(true) || batch.ForegroundChanged;
    }

    private Step Prepare(StepRequest step, long? id)
    {
        var definition = engine.Value.Tools.FirstOrDefault(tool => tool.Name == step.Tool);
        if (definition is not { CanBeStep: true })
        {
            throw new ToolException(ToolErrors.InvalidArguments, $"{step.Tool} cannot be a step.");
        }

        var arguments = step.Arguments ?? new JsonObject();
        arguments.Remove("session");
        if (id is not null && LacksWindow(definition.InputSchema, arguments))
        {
            arguments["window"] = id;
        }

        return new Step(
            step.Tool, JsonElement.Parse(arguments.ToJsonString()), TimeSpan.FromMilliseconds(step.DelayMs));
    }

    internal sealed record BatchRequest(
        IReadOnlyList<StepRequest> Steps,
        long? Window = null,
        bool StopOnForegroundChange = false,
        [property: Description("Stop when a window, dialog or menu opens.")] bool StopOnNewWindow = false);

    internal sealed record StepRequest(
        string Tool,
        JsonObject? Arguments = null,
        [property: Range(0, LongestPauseMs), Description("Pause before the next step.")] int DelayMs = 0);

    private sealed record Step(string Tool, JsonElement Arguments, TimeSpan Pause);
}
