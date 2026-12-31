using System.Collections.Generic;

namespace Whippoorwill.Core;

internal static class ObservedFrameExtensions
{
    internal static (ObservedFrame Frame, RegionView View)? FindPicture(
        this IReadOnlyDictionary<(string Session, nint Window), ObservedFrame> frames,
        string session,
        string id)
    {
        foreach (var (key, frame) in frames)
        {
            if (key.Session == session && frame.FindPicture(id) is { } view)
            {
                return (frame, view);
            }
        }

        return null;
    }
}
