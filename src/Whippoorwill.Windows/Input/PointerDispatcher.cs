using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal sealed class PointerDispatcher(
    IWin32Platform win32,
    WindowHitTester hitTester,
    NativeEditInput edits,
    BrowserFocusReader focus,
    BrowserPageInvoker page,
    InputSender sender,
    ICursorOverlay cursor,
    TimeProvider time) : IPointerDispatcher
{
    private const int DragStepMs = 20;

    private static readonly TimeSpan PressPause = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan ReleasePause = TimeSpan.FromMilliseconds(27);
    private static readonly TimeSpan WheelPause = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan SelectionPause = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan SelectionWait = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<int, (PixelPoint Point, long Time)> _lastClicks = [];

    public async ValueTask<TextTarget?> ClickAsync(
        PointerTarget target,
        PointerClick click,
        CancellationToken cancellationToken)
    {
        var act = new CursorAct(GetName(click), click);
        (target, var hit, var visit) = await LandAsync(target, act, cancellationToken).ConfigureAwait(false);
        using var landed = visit;
        if (click.ForTyping)
        {
            hitTester.EnsureTextTarget(target, hit, cancellationToken);
        }

        var plain = click is { Button: PointerButton.Left, Count: 1, Modifiers: PointerModifiers.None };
        if (win32.HasBrowserConflict(target.Window, hit.ClassName))
        {
            return page.Click(target, hit, click, cancellationToken);
        }

        if (plain && !click.ForTyping && NeedsButtonMessage(hit))
        {
            win32.EnsureInputAllowed(target.Window, cancellationToken);
            return win32.PostButtonClick(hit.Receiver) ? null : throw new ToolException(ToolErrors.InputRejected);
        }

        await WaitForSingleClickAsync(target, hit, cancellationToken).ConfigureAwait(false);
        var previous = click.Button == PointerButton.Left
            ? await focus.ReadPriorFocusAsync(target, hit, click, cancellationToken)
                .ConfigureAwait(false)
            : null;
        hitTester.EnsureStillThere(target, hit, cancellationToken);
        win32.EnsureNoBrowserConflict(target.Window, hit.ClassName);
        await sender.SendAsync(PressAsync).ConfigureAwait(false);
        if (TargetClassifier.HasFieldsWithoutWindows(hit.ClassName))
        {
            _lastClicks[target.Window.ProcessId] = (target.Point, time.GetTimestamp());
        }

        return click.Button == PointerButton.Left ? CreateKeyboardTarget(target, hit, previous) : null;

        async ValueTask PressAsync(Action<bool> ensurePosted)
        {
            // Chromium accepts the press coordinates directly. A preceding hover can reveal a different control.
            if (click.ForTyping && TargetClassifier.IsChromium(target.Window.ClassName, hit.ClassName))
            {
                hitTester.EnsureTextTarget(target, hit, cancellationToken);
            }
            else
            {
                ensurePosted(win32.PostMouseMove(hit.Receiver, hit.LocalPoint, modifiers: click.Modifiers));
            }

            for (var stroke = 1; stroke <= click.Count; stroke++)
            {
                var isDoubleClick = stroke == 2 && win32.TakesDoubleClicks(hit.Receiver);

                // Landing already synchronized the first stroke.
                if (stroke > 1)
                {
                    await visit.WaitForStrokeAsync(stroke, cancellationToken).ConfigureAwait(false);
                }

                hitTester.EnsureStillThere(target, hit, cancellationToken);
                win32.EnsureNoBrowserConflict(target.Window, hit.ClassName);
                ensurePosted(PostButton(isDoubleClick ? MouseButtonEvent.DoubleClick : MouseButtonEvent.Down));
                ensurePosted(PostButton(MouseButtonEvent.Up));
            }

            if (click is { Button: PointerButton.Left, Count: 3 } && edits.IsEdit(hit.Receiver))
            {
                if (!win32.IsKeyboardReceiver(target.Window, hit.Receiver))
                {
                    throw new ToolException(ToolErrors.KeyboardTargetUnavailable);
                }

                win32.EnsureInputAllowed(target.Window, cancellationToken);
                ensurePosted(win32.PostSelectAllEdit(hit.Receiver));
                await WaitForSelectionAsync(hit.Receiver, cancellationToken).ConfigureAwait(false);
            }
        }

        bool PostButton(MouseButtonEvent kind)
        {
            return win32.PostMouseButton(hit.Receiver, click.Button, kind, hit.LocalPoint, click.Modifiers);
        }
    }

    public async ValueTask HoverAsync(PointerTarget target, CancellationToken cancellationToken)
    {
        var (_, hit, visit) = await LandAsync(target, new CursorAct("Hover"), cancellationToken).ConfigureAwait(false);
        using var landed = visit;
        if (!win32.PostMouseMove(hit.Receiver, hit.LocalPoint))
        {
            throw new ToolException(ToolErrors.InputRejected);
        }
    }

    public async ValueTask<TextTarget?> DragAsync(
        PointerTarget from,
        PointerTarget to,
        int durationMs,
        CancellationToken cancellationToken)
    {
        var hit = hitTester.FindReceiver(from);
        var current = hit.LocalPoint;
        var pull = new PixelPoint(to.Point.X - from.Point.X, to.Point.Y - from.Point.Y);
        if (pull == default || Interpolate(1) is not { } end || !FitsInMessage(end.Local))
        {
            throw new ToolException(ToolErrors.InvalidDrag, "The drag has no length or goes too far.");
        }

        var destination = hitTester.FindReceiver(to);
        using var visit = await cursor
            .VisitAsync(from, new CursorAct("Drag", Pull: pull), cancellationToken)
            .ConfigureAwait(false);
        var previous = await focus.ReadPriorFocusAsync(from, hit, null, cancellationToken).ConfigureAwait(false);
        hitTester.EnsureStillThere(from, hit, cancellationToken);
        hitTester.EnsureStillThere(to, destination, cancellationToken);
        if (win32.HasBrowserConflict(from.Window, hit.ClassName))
        {
            var release = page.PrepareDrag(from, to, hit, destination, cancellationToken);
            await MoveAsync(null).ConfigureAwait(false);
            return release();
        }

        await sender.SendAsync(PullAsync).ConfigureAwait(false);
        return CreateKeyboardTarget(from, hit, previous);

        async ValueTask PullAsync(Action<bool> ensurePosted)
        {
            ensurePosted(win32.PostMouseMove(hit.Receiver, hit.LocalPoint));
            await PauseAsync(PressPause, cancellationToken).ConfigureAwait(false);
            hitTester.EnsureStillThere(from, hit, cancellationToken);
            win32.EnsureNoBrowserConflict(from.Window, hit.ClassName);
            ensurePosted(PostButton(MouseButtonEvent.Down, hit.LocalPoint));
            try
            {
                await PauseAsync(PressPause, cancellationToken).ConfigureAwait(false);
                await MoveAsync(ensurePosted).ConfigureAwait(false);
            }
            finally
            {
                await PauseAsync(ReleasePause, CancellationToken.None).ConfigureAwait(false);

                // Release on cancellation only if the original window still owns the receiver.
                ensurePosted(win32.GetWindowProcessId(hit.Receiver) == from.Window.ProcessId &&
                    win32.GetRootAncestor(hit.Receiver) == from.Window.Handle &&
                    PostButton(MouseButtonEvent.Up, current));
            }
        }

        async ValueTask MoveAsync(Action<bool>? ensurePosted)
        {
            var started = time.GetTimestamp();
            var steps = Math.Max(2, (int)Math.Ceiling(durationMs / (double)DragStepMs));
            for (var step = 1; step <= steps; step++)
            {
                var progress = step / (double)steps;
                await PauseAsync(
                        TimeSpan.FromMilliseconds(durationMs * progress) - time.GetElapsedTime(started),
                        cancellationToken)
                    .ConfigureAwait(false);
                hitTester.EnsureUnchanged(from.Window, hit);
                var (offset, local) = Interpolate(progress) ?? throw new ToolException(ToolErrors.WindowUnavailable);
                if (ensurePosted is not null)
                {
                    win32.EnsureNoBrowserConflict(from.Window, hit.ClassName);
                    cancellationToken.ThrowIfCancellationRequested();
                    current = local;
                    ensurePosted(win32.PostMouseMove(hit.Receiver, current, leftButtonDown: true));
                }

                visit.Pull(offset.X, offset.Y);
            }
        }

        // Mirrored windows measure X from the right.
        (PixelPoint Offset, PixelPoint Local)? Interpolate(double progress)
        {
            var offset = new PixelPoint((int)(pull.X * progress), (int)(pull.Y * progress));
            var screen = new PixelPoint(hit.ScreenPoint.X + offset.X, hit.ScreenPoint.Y + offset.Y);
            using var dpi = win32.EnterPerMonitorDpiAwareness();
            return win32.ScreenToClient(hit.Receiver, screen) is { } local ? (offset, local) : null;
        }

        bool PostButton(MouseButtonEvent kind, PixelPoint point)
        {
            return win32.PostMouseButton(hit.Receiver, PointerButton.Left, kind, point);
        }
    }

    public async ValueTask ScrollAsync(
        PointerTarget target,
        int ticksX,
        int ticksY,
        CancellationToken cancellationToken)
    {
        (target, var hit, var visit) = await LandAsync(target, new CursorAct("Scroll"), cancellationToken)
            .ConfigureAwait(false);
        using var landed = visit;
        if (!FitsInMessage(hit.ScreenPoint))
        {
            throw new ToolException(ToolErrors.UnsupportedAction, "The point is too far out on the desktop.");
        }

        hitTester.EnsureWheelArrives(target.Window, hit);
        await sender.SendAsync(TurnWheelAsync).ConfigureAwait(false);

        async ValueTask TurnWheelAsync(Action<bool> ensurePosted)
        {
            ensurePosted(win32.PostMouseMove(hit.Receiver, hit.LocalPoint));
            for (var tick = 0; tick < Math.Abs(ticksY) + Math.Abs(ticksX); tick++)
            {
                await PauseAsync(WheelPause, cancellationToken).ConfigureAwait(false);
                hitTester.EnsureUnchanged(target.Window, hit);
                hitTester.EnsureWheelArrives(target.Window, hit);

                // Positive wheel deltas mean up on the vertical axis and right on the horizontal axis.
                var horizontal = tick >= Math.Abs(ticksY);
                var direction = horizontal ? ticksX : -ticksY;
                cancellationToken.ThrowIfCancellationRequested();
                ensurePosted(win32.PostMouseWheel(hit.Receiver, horizontal, direction, hit.ScreenPoint));
            }
        }
    }

    private static bool FitsInMessage(PixelPoint point)
    {
        return point.X is >= short.MinValue and <= short.MaxValue &&
            point.Y is >= short.MinValue and <= short.MaxValue;
    }

    private static string GetName(PointerClick click)
    {
        return click switch
        {
            { Count: 3 } => "Triple click",
            { Count: 2 } => "Double click",
            { Button: PointerButton.Right } => "Right click",
            { Button: PointerButton.Middle } => "Middle click",
            _ => "Click"
        };
    }

    /// <summary>Follows one layout change during flight and cancels if the control moves again.</summary>
    private async ValueTask<(PointerTarget Target, HitTarget Hit, ICursorVisit Visit)> LandAsync(
        PointerTarget target,
        CursorAct act,
        CancellationToken cancellationToken)
    {
        for (var isLast = false; ; isLast = true)
        {
            var hit = hitTester.FindReceiver(target);
            var visit = await cursor.VisitAsync(target, act, cancellationToken).ConfigureAwait(false);
            try
            {
                if (isLast || target.Locator?.Locate(target.Window) is not { } place || place == target.Place)
                {
                    hitTester.EnsureStillThere(target, hit, cancellationToken);
                    return (target, hit, visit);
                }

                target = target with { Place = place };
            }
            catch
            {
                visit.Dispose();
                throw;
            }

            visit.Dispose();
        }
    }

    /// <summary>Waits for the control to apply the selection before typing can replace it.</summary>
    private async ValueTask WaitForSelectionAsync(nint edit, CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        while (!win32.IsWindowAnswering(edit) || !win32.IsAllSelectedInEdit(edit))
        {
            if (time.GetElapsedTime(started) >= SelectionWait)
            {
                throw new ToolException(
                    ToolErrors.PartialInput, "The field did not select its text in time. Look before you go on.");
            }

            await PauseAsync(SelectionPause, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Spaces this dispatcher's nearby clicks to avoid unintended double-clicks.</summary>
    private Task WaitForSingleClickAsync(PointerTarget target, HitTarget hit, CancellationToken cancellationToken)
    {
        if (!TargetClassifier.HasFieldsWithoutWindows(hit.ClassName) ||
            !_lastClicks.TryRemove(target.Window.ProcessId, out var last) ||
            !win32.AreCloseEnoughForDoubleClick(hit.Receiver, last.Point, target.Point))
        {
            return Task.CompletedTask;
        }

        return PauseAsync(win32.GetDoubleClickTime() - time.GetElapsedTime(last.Time), cancellationToken);
    }

    private KeyboardTarget CreateKeyboardTarget(
        PointerTarget target,
        HitTarget hit,
        BrowserFocusReader.PriorFocus? previous)
    {
        var isBrowser = TargetClassifier.IsChromium(target.Window.ClassName, hit.ClassName);
        return new KeyboardTarget(target, hit.Receiver)
        {
            Focus = isBrowser
                ? new BrowserFocus(
                    focus, target.Window, hit.Receiver, focus.SettleAfterClickAsync(target, hit, previous))
                : null
        };
    }

    private bool NeedsButtonMessage(HitTarget hit)
    {
        if (!win32.IsOwnerDrawButton(hit.Receiver))
        {
            return TargetClassifier.IsNativeButton(hit.ClassName);
        }

        // WinForms ignores ordinary mouse clicks on covered buttons.
        return TargetClassifier.IsWinFormsButton(hit.ClassName) && hitTester.IsCovered(hit);
    }

    private Task PauseAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        return duration > TimeSpan.Zero ? Task.Delay(duration, time, cancellationToken) : Task.CompletedTask;
    }
}
