namespace Whippoorwill.Abstractions;

/// <summary>Text and optional image returned by a tool.</summary>
/// <param name="Text">Tool output or error description.</param>
/// <param name="Png">Optional PNG-encoded screenshot.</param>
/// <param name="Error">A code from <see cref="ToolErrors"/>, or null on success.</param>
public sealed record ToolResult(string Text, byte[]? Png = null, string? Error = null)
{
    /// <summary>Formats a failure with the error code and optional detail.</summary>
    public static ToolResult Fail(string error, string? detail = null)
    {
        return new(detail is null ? error : $"{error}: {detail}", Error: error);
    }
}
