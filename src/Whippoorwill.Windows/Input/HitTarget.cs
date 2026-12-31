using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows.Input;

internal sealed record HitTarget(
    nint Receiver,
    PixelPoint LocalPoint,
    PixelPoint ScreenPoint,
    string ClassName);
