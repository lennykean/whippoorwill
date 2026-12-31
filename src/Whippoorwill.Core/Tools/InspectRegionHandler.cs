using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class InspectRegionHandler(
    WindowResolver windows,
    IScreenCapture capture,
    FrameStore frames,
    InputGate inputs,
    RegionViewService views) : IToolHandler
{
    public ToolDefinition Definition { get; } = new(
        "inspect_region",
        "Take a picture of a window without an outline, or enlarge a part of the picture with this screenshot_id: a " +
        "region in its pixels, or cells of its grid (C2 or C2:F5). The result has its own screenshot_id.",
        ReadOnly: true,
        ToolArguments<InspectRegionRequest>.Schema);

    public ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<InspectRegionRequest>.Read(arguments);
        var (window, image, frame, parent, inputCount) = ResolveSource(request);
        var bounds = request switch
        {
            { Region: { } region, Cells: null } => region.Resolve(window, parent),
            { Region: null, Cells: { } cells } =>
                parent?.Select(cells) ?? throw new ToolException(ToolErrors.InvalidCells),
            { Region: null, Cells: null } => parent?.Bounds ?? window.Area,
            _ => throw new ToolException(ToolErrors.InvalidArguments, "Pass a region or cells, not both.")
        };
        var view = views.CreateView(bounds, request.Grid, request.Scale);
        view.EnsureReadable();
        var png = RegionRenderer.Render(image, view);
        var freshness = frame is null ? windows.DescribeFreshness(window) : string.Empty;
        frame ??= frames.Store(window, [], image, inputCount);
        var id = frames.AddPicture(frame, view);
        return ValueTask.FromResult(new ToolResult(
            $"screenshot {id} of window {window.Handle}{Describe(view, window)}{freshness}", png));
    }

    private static string Describe(RegionView view, WindowInfo window)
    {
        var bounds = view.Bounds;
        var part = bounds == window.Area
            ? string.Empty
            : $", showing {bounds.Width}x{bounds.Height} of its pixels from {bounds.X},{bounds.Y}";
        var scale = view.Scale.ToString("0.##", CultureInfo.InvariantCulture);
        return view.Scale == 1 ? part : $"{part}, scaled by {scale}";
    }

    private (
        WindowInfo Window,
        WindowImage Image,
        ObservedFrame? Frame,
        RegionView? Parent,
        int InputCount) ResolveSource(InspectRegionRequest request)
    {
        if (request.ScreenshotId is { } id)
        {
            return frames.FindPicture(id) is var (frame, view) && inputs.IsCurrent(frame)
                ? (frame.Window, frame.Image!, frame, view, frame.InputCount)
                : throw new ToolException(ToolErrors.StaleScreenshot);
        }

        var window = windows.Resolve(request.Window, request.App);
        windows.EnsureAnswering(window);
        var inputCount = inputs.Count(window.Handle);
        var image = capture.CaptureClientArea(window) ?? throw new ToolException(ToolErrors.ScreenshotUnavailable);
        return (window, image, null, null, inputCount);
    }

    internal sealed record InspectRegionRequest(
        long? Window = null,
        string? App = null,
        string? ScreenshotId = null,
        RegionRequest? Region = null,
        string? Cells = null,
        [property: Range(0, 26), Description("Cells per axis, 0 for a clean picture.")] int Grid = 10,
        [property: Range(1, 64)] int? Scale = null);
}
