using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class WaitForHandler(
    WindowResolver windows,
    FrameStore frames,
    InputGate inputs,
    RegionViewService views,
    IWindowCatalog catalog,
    IScreenCapture capture,
    TimeProvider time) : IToolHandler
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    internal enum WaitCondition
    {
        Settled,
        Changed,
        NewWindow,
        TitleChanged,
        TitleContains
    }

    public ToolDefinition Definition { get; } = new(
        "wait_for",
        "Wait for a window. After input, settled is the safe choice: the picture no longer changes. new_window (also " +
        "a dialog or menu) and title_changed match what happened since your last input too, and changed with a " +
        "region what changed since your last picture. The region is in window pixels, or in those of the picture " +
        "with this screenshot_id.",
        ReadOnly: true,
        ToolArguments<WaitForRequest>.Schema)
    {
        // The tool that satisfies this wait may need the same window.
        TakesTurns = false
    };

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<WaitForRequest>.Read(arguments);
        var target = windows.Resolve(request.Window);
        var started = time.GetTimestamp();
        var timeout = TimeSpan.FromMilliseconds(request.TimeoutMs);
        var find = Watch(target, request);
        for (var current = target; ; current = Refresh(target))
        {
            var elapsed = time.GetElapsedTime(started);
            var inputCount = inputs.Count(target.Handle);
            if (find(current) is { } match)
            {
                return CreateResult(request, current, match, inputCount, elapsed);
            }

            if (elapsed >= timeout)
            {
                throw new ToolException(ToolErrors.WaitTimeout);
            }

            var remaining = timeout - elapsed;
            await Task.Delay(remaining < Interval ? remaining : Interval, time, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Builds a stateful check that returns evidence when the condition is met.</summary>
    private Func<WindowInfo, Match?> Watch(WindowInfo target, WaitForRequest request)
    {
        switch (request.Condition)
        {
            case WaitCondition.NewWindow:
                return WatchWindows(target);
            case WaitCondition.TitleChanged:
                var before = inputs.FindWindowsBefore(target)?.FirstOrDefault(window => window.Handle == target.Handle);
                return WatchTitle(title => title != (before ?? target).Title);
            case WaitCondition.TitleContains:
                return request.Text is { Length: > 0 } text
                    ? WatchTitle(title => title.Contains(text, StringComparison.OrdinalIgnoreCase))
                    : throw new ToolException(ToolErrors.InvalidArguments, "title_contains needs a text.");
        }

        // Minimized windows have no usable client bounds.
        var region = target.Minimized ? null : request.Region?.Resolve(target, FindView(target, request.ScreenshotId));
        return request.Condition == WaitCondition.Changed
            ? WatchForChange(target, region)
            : WatchUntilSettled(region, request.StableMs);
    }

    /// <summary>Uses an older screenshot for region coordinates even after input invalidates its pixels.</summary>
    private RegionView? FindView(WindowInfo target, string? screenshotId)
    {
        if (screenshotId is null)
        {
            return null;
        }

        return frames.FindPicture(screenshotId) is var (frame, view) && frame.IsOf(target)
            ? view
            : throw new ToolException(ToolErrors.StaleScreenshot);
    }

    private Func<WindowInfo, Match?> WatchTitle(Func<string, bool> isWanted)
    {
        return current =>
        {
            if (!isWanted(current.Title))
            {
                return null;
            }

            if (inputs.FindWindowsBefore(current) is { } before)
            {
                inputs.SetWindowsBefore(
                    current, [.. before.Select(window => window.Handle == current.Handle ? current : window)]);
            }

            return new Match();
        };
    }

    private Func<WindowInfo, Match?> WatchWindows(WindowInfo target)
    {
        var before = inputs.FindWindowsBefore(target);
        var known = (before ?? catalog.Enumerate()).Select(window => window.Handle).ToHashSet();
        return current =>
        {
            WindowInfo[] opened =
            [
                .. catalog.Enumerate().Where(window => !known.Contains(window.Handle) && window.IsRelatedTo(current))
            ];
            if (opened.Length == 0)
            {
                return null;
            }

            if (before is not null)
            {
                inputs.SetWindowsBefore(current, [.. before, .. opened]);
            }

            return new Match(Opened: opened);
        };
    }

    private Func<WindowInfo, Match?> WatchForChange(WindowInfo target, PixelRect? region)
    {
        if (region is not null && frames.HasLostLastSeen(target))
        {
            throw new ToolException(ToolErrors.StaleScreenshot);
        }

        WindowImage? baseline = null;
        return current =>
        {
            var image = Capture(current);
            if (baseline is null)
            {
                baseline = image ?? throw new ToolException(ToolErrors.ScreenshotUnavailable);

                // Exclude the button press itself from the change we are waiting for.
                return region is not null && frames.GetLastSeen(current) is { } seen && !image.Matches(seen, region)
                    ? See(current, image, region)
                    : null;
            }

            return image is not null && !image.Matches(baseline, region) ? See(current, image, region) : null;
        };
    }

    private Func<WindowInfo, Match?> WatchUntilSettled(PixelRect? region, int stableMs)
    {
        var isFirst = true;
        WindowImage? last = null;
        long stableSince = 0;
        return current =>
        {
            var image = Capture(current);
            if (isFirst && image is null)
            {
                throw new ToolException(ToolErrors.ScreenshotUnavailable);
            }

            if (region is { } area && !current.Area.Contains(area))
            {
                throw new ToolException(ToolErrors.WindowChanged, "The region is no longer inside the window.");
            }

            isFirst = false;
            if (last is null || image is null || !image.Matches(last, region))
            {
                last = image;
                stableSince = time.GetTimestamp();
                return null;
            }

            return time.GetElapsedTime(stableSince).TotalMilliseconds >= stableMs ? See(current, image, region) : null;
        };
    }

    private Match See(WindowInfo window, WindowImage image, PixelRect? region)
    {
        if (region is { } area && window.Area.Contains(area) && frames.GetLastSeen(window) is { } seen)
        {
            // Preserve the baseline outside the region for subsequent waits.
            frames.SetLastSeen(window, seen.WithRegion(image, area));
        }

        return new Match(image);
    }

    private ToolResult CreateResult(
        WaitForRequest request,
        WindowInfo window,
        Match match,
        int inputCount,
        TimeSpan elapsed)
    {
        var lines = new List<string> { $"after {elapsed.TotalMilliseconds:0} ms" };
        lines.AddRange((match.Opened ?? [window]).Select(window => window.Describe()));
        var usesPixels = match.Image is not null || request.IncludeScreenshot;
        var freshness = usesPixels ? windows.DescribeFreshness(window) : string.Empty;
        if (!request.IncludeScreenshot || (match.Image ?? TryCapture(window)) is not { } image)
        {
            return new ToolResult(string.Join('\n', lines) + freshness);
        }

        var view = views.CreateOverviewView(window.Area, 0);
        lines[0] += $", screenshot {frames.AddPicture(frames.Store(window, [], image, inputCount), view)}";
        return new ToolResult(string.Join('\n', lines) + freshness, RegionRenderer.Render(image, view));
    }

    private WindowInfo Refresh(WindowInfo original)
    {
        // Windows can reuse a closed window's handle.
        var current = catalog.Find(original.Handle);
        return current?.ProcessId == original.ProcessId && current.ClassName == original.ClassName
            ? current
            : throw new ToolException(ToolErrors.WindowNotFound);
    }

    private WindowImage? Capture(WindowInfo window)
    {
        if (window.Minimized)
        {
            throw new ToolException(ToolErrors.WindowUnavailable, "The window is minimized.");
        }

        windows.EnsureAnswering(window);
        return capture.CaptureClientArea(window);
    }

    private WindowImage? TryCapture(WindowInfo window)
    {
        return window.Minimized || catalog.IsHung(window.Handle) ? null : capture.CaptureClientArea(window);
    }

    internal sealed record WaitForRequest(
        long Window,
        WaitCondition Condition,
        string? Text = null,
        RegionRequest? Region = null,
        string? ScreenshotId = null,
        [property: Range(50, 5000)] int StableMs = 300,
        [property: Range(100, 30000)] int TimeoutMs = 5000,
        bool IncludeScreenshot = false);

    private sealed record Match(WindowImage? Image = null, IReadOnlyList<WindowInfo>? Opened = null);
}
