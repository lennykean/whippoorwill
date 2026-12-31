using System.Collections.Generic;

using ModelContextProtocol.Protocol;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Mcp;

internal static class ToolResultExtensions
{
    internal static CallToolResult ToCallToolResult(this ToolResult result)
    {
        var content = new List<ContentBlock> { new TextContentBlock { Text = result.Text } };
        if (result.Png is not null)
        {
            content.Add(ImageContentBlock.FromBytes(result.Png, "image/png"));
        }

        return new CallToolResult { IsError = result.Error is not null, Content = content };
    }
}
