using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class GetWindowStateHandler(
    WindowResolver windows,
    IWindowInspector inspector,
    IScreenCapture capture,
    FrameStore frames,
    InputGate inputs,
    RegionViewService views) : IToolHandler
{
    private const int UsualControls = 500;
    private const int MostControls = 5000;
    private const int DeepestLevel = 64;

    public ToolDefinition Definition { get; } = new(
        "get_window_state",
        "Look at a window: a picture and an outline of its controls. Each line of the outline is element_index, " +
        "role, \"name\" or #\"id\", =\"value\", on, off or selected, disabled, @x,y of the center in window pixels. " +
        "After input, an element_index works only if the same control can still be identified. An unnamed native " +
        "field may have its own handle. For ambiguous controls, look again. inspect_region returns the picture alone.",
        ReadOnly: true,
        ToolArguments<GetWindowStateRequest>.Schema);

    public ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<GetWindowStateRequest>.Read(arguments);
        var window = windows.Resolve(request.Window, request.App);
        windows.EnsureAnswering(window);
        var view = views.CreateOverviewView(window.Area, request.Grid);
        if (request.IncludeScreenshot)
        {
            view.EnsureReadable();
        }

        var limit = request.AllControls ? MostControls : UsualControls;
        var options = new InspectionOptions(limit, DeepestLevel, request.TextLimit, request.AllControls);
        var inputCount = inputs.Count(window.Handle);
        var (controls, image) = Look();
        if (controls is null || (image is null && request.IncludeScreenshot))
        {
            windows.WaitUntilAnswering(window);
            (controls, image) = Look();
        }

        windows.EnsureAnswering(window);
        cancellationToken.ThrowIfCancellationRequested();
        var frame = frames.Store(window, controls?.Controls ?? [], image, inputCount);

        var picture = (image, request.IncludeScreenshot) switch
        {
            (not null, _) => $", screenshot {frames.AddPicture(frame, view)}",
            (null, true) => ", no picture of it could be taken",
            _ => string.Empty
        };
        var lines = ControlOutline.Write(controls, request.AllControls)
            .Prepend(
                $"window {window.Describe()}, {window.Width}x{window.Height}{picture}" +
                windows.DescribeFreshness(window));
        return ValueTask.FromResult(new ToolResult(
            string.Join('\n', lines), image is null ? null : RegionRenderer.Render(image, view)));

        (InspectedControls? Controls, WindowImage? Image) Look()
        {
            // A second preview would trigger another page visibility change.
            if (!request.IncludeScreenshot)
            {
                capture.RequestFrame(window);
            }

            var pixels = request.IncludeScreenshot ? capture.CaptureClientArea(window) : null;
            return (inspector.InspectControls(window, options, cancellationToken), pixels);
        }
    }

    internal sealed record GetWindowStateRequest(
        long? Window = null,
        string? App = null,
        bool IncludeScreenshot = true,
        [property: Description("Also list the controls that are out of view, and more than 500.")]
        bool AllControls = false,
        [property: Range(1, 100000), Description("Characters per name and value.")] int TextLimit = 500,
        [property: Range(0, 26), Description("Cells per axis on the picture, so that you can name one, such as C2.")]
        int Grid = 0);
}
