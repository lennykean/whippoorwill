using System;
using System.Threading;
using System.Threading.Tasks;

namespace Whippoorwill.Abstractions;

/// <summary>Reserves the cursor for a single gesture until disposed.</summary>
public interface ICursorVisit : IDisposable
{
    /// <summary>Waits for a specific stroke of a multi-click gesture. Landing is stroke one.</summary>
    ValueTask WaitForStrokeAsync(int number, CancellationToken cancellationToken);

    /// <summary>Moves the cursor by the given pixel offsets from the start of the drag.</summary>
    void Pull(int offsetX, int offsetY);
}
