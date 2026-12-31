using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

/// <summary>Parses the user-visible text of tool results.</summary>
internal static class ToolResultExtensions
{
    internal static string FindScreenshotId(this ToolResult result)
    {
        var match = Regex.Match(result.Text, @"screenshot (\w+)");
        Assert.That(match.Success, Is.True, result.Text);
        return match.Groups[1].Value;
    }

    /// <summary>Finds a control by role, quoted name and occurrence, ignoring tree indentation.</summary>
    internal static string FindLine(this ToolResult result, string control, int row = 0)
    {
        var lines = result.Text.Split('\n').Select(line => line.Trim());
        return lines.Where(line => line.Split(' ', 2)[^1].StartsWith(control, StringComparison.Ordinal)).ElementAt(row);
    }

    internal static int FindIndex(this ToolResult result, string control, int row = 0)
    {
        return int.Parse(result.FindLine(control, row).Split(' ')[0], CultureInfo.InvariantCulture);
    }
}
