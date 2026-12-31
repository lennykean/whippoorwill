using System;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

/// <summary>Reuses the active field to preserve the caret or selection across calls.</summary>
internal sealed class FieldInput(
    WindowResolver windows,
    TargetResolver targets,
    InputGate inputs,
    IPointerDispatcher pointer,
    IKeyboardDispatcher keyboard)
{
    internal TextTarget Find(long? id)
    {
        var window = windows.ResolveForInput(id);
        return inputs.FindTextTarget(window) ?? throw new ToolException(ToolErrors.ClickRequired);
    }

    /// <summary>Sends text to a field and reports whether its window came forward.</summary>
    internal async ValueTask<bool> SendAsync(
        PlaceRequest place,
        Func<TextTarget, ValueTask<TextTarget?>> send,
        CancellationToken cancellationToken)
    {
        if (place is { ElementIndex: null, X: null, Y: null, Cell: null })
        {
            return await SendAsync(Find(place.Window)).ConfigureAwait(false);
        }

        var field = targets.Resolve(place, out var last);
        if (last is { MayHaveMoved: false } && IsSame(last.Field, field))
        {
            var current = last with { Field = field };
            if (!await keyboard.NeedsClickAsync(current, cancellationToken).ConfigureAwait(false))
            {
                inputs.RememberTextTarget(current);
                return await SendToFieldAsync(current).ConfigureAwait(false);
            }
        }

        var click = new PointerClick { ForTyping = true, PreviousTarget = field.Locator is null ? null : last };
        var cameToFront = await inputs
            .SendAsync(field, () => pointer.ClickAsync(field, click, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        if (cameToFront)
        {
            throw new ToolException(
                ToolErrors.PartialInput,
                "The click brought the window to the front, so nothing was typed yet. Repeat the call to type.");
        }

        var clicked = inputs.FindTextTarget(field.Window) ??
            throw new ToolException(ToolErrors.PartialInput, "The control got a click, but it takes no text.");
        try
        {
            return await SendToFieldAsync(clicked).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw new ToolException(ToolErrors.PartialInput, "The field was clicked before input was cancelled.");
        }
        catch (ToolException e) when (e.Error != ToolErrors.PartialInput)
        {
            throw new ToolException(
                ToolErrors.PartialInput,
                $"The control got a click, but no text. {e.Detail ?? ToolAdvice.For(e.Error)}");
        }

        async ValueTask<bool> SendToFieldAsync(TextTarget target)
        {
            try
            {
                return await SendAsync(target).ConfigureAwait(false);
            }
            catch (ToolException e) when (e.Error == ToolErrors.ClickRequired)
            {
                throw new ToolException(e.Error, "Something else took the focus from the field. Repeat the call.");
            }
        }

        ValueTask<bool> SendAsync(TextTarget target)
        {
            return inputs.SendAsync(target, () => send(target), cancellationToken);
        }
    }

    /// <summary>Compares control identity, falling back to role and bounds when both locators are absent.</summary>
    private static bool IsSame(PointerTarget one, PointerTarget other)
    {
        return one.Locator is { } locator && other.Locator is { } otherLocator
            ? locator.FindsSameAs(otherLocator)
            : one.Locator is null && other.Locator is null && one.Role == other.Role && one.Place == other.Place;
    }
}
