using System;

namespace Whippoorwill.Abstractions;

/// <summary>A tool failure with a stable error code and optional recovery advice.</summary>
public sealed class ToolException(string error, string? detail = null) : Exception(detail ?? error)
{
    /// <summary>Gets the error code from <see cref="ToolErrors"/>.</summary>
    public string Error => error;

    /// <summary>Optional explanation or recovery advice for the caller.</summary>
    public string? Detail => detail;
}
