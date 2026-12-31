using System;

namespace Whippoorwill.Abstractions;

/// <summary>Tracks one tool invocation until disposal.</summary>
public interface ITraceActionScope : IDisposable
{
    /// <summary>Records the final status, typically <c>ok</c> or a tool error code.</summary>
    void Complete(string status);
}
