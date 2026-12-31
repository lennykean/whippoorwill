using System.Threading;
using System.Threading.Tasks;

namespace Whippoorwill.Abstractions;

/// <summary>Shows one independent cursor per agent session.</summary>
public interface ICursorOverlay
{
    /// <summary>Waits for earlier visits and the flight to the target before input can begin.</summary>
    /// <returns>A visit that reserves the cursor until disposed.</returns>
    /// <exception cref="ToolException">The cursor did not land in time.</exception>
    ValueTask<ICursorVisit> VisitAsync(PointerTarget target, CursorAct act, CancellationToken cancellationToken);

    /// <summary>Performs barrel rolls at the current position.</summary>
    ValueTask BarrelRollAsync(int count, CancellationToken cancellationToken);

    /// <summary>Delays the idle timeout of a visible cursor.</summary>
    void KeepAlive();

    /// <summary>Checks whether another Whippoorwill process shows a cursor on this desktop.</summary>
    bool IsDesktopShared();
}
