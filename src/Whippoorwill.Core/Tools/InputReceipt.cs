using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

/// <summary>Reports dispatch status. Only a subsequent observation can confirm the effect.</summary>
internal static class InputReceipt
{
    internal const string Sent = "sent";

    internal static ToolResult Create(bool cameToFront, string done = Sent)
    {
        return new ToolResult(cameToFront ? $"{done}, and the window came to the front" : done);
    }
}
