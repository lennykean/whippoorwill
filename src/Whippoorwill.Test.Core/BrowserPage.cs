using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using NUnit.Framework;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

/// <summary>Drives a browser window through the same tools an agent uses.</summary>
internal sealed class BrowserPage(RealDesktop desktop, nint window)
{
    private string Title => desktop.Get<IWindowCatalog>().Find(window)?.Title ?? "closed";

    /// <summary>Waits for a control by role and quoted name, then returns its element index.</summary>
    internal int Find(string control)
    {
        ToolResult? look = null;
        Assert.That(
            () => (look = Call("get_window_state", """{"include_screenshot":false}""")).Text,
            Does.Contain($" {control}").After(5).Seconds.PollEvery(50).MilliSeconds);
        return look!.FindIndex(control);
    }

    /// <summary>Waits for a control of the browser itself by the start of its name. Its role differs.</summary>
    internal int FindByName(string name)
    {
        ToolResult? look = null;
        var pattern = $"^ *(\\d+) \\w+ \"{Regex.Escape(name)}";
        Assert.That(
            () => (look = Call("get_window_state", """{"include_screenshot":false}""")).Text,
            Does.Match($"(?m){pattern}").After(5).Seconds.PollEvery(50).MilliSeconds);
        var index = Regex.Match(look!.Text, pattern, RegexOptions.Multiline).Groups[1].Value;
        return int.Parse(index, CultureInfo.InvariantCulture);
    }

    /// <summary>Finds the address bar by its content, because its name differs between browsers.</summary>
    internal string FindAddressBar()
    {
        var look = Call("get_window_state", """{"include_screenshot":false}""");
        var control = Regex.Match(look.Text, "^ *\\d+ (Edit \"[^\"]+\") =\"[^\"]*localhost:", RegexOptions.Multiline);
        Assert.That(control.Success, Is.True, look.Text);
        return control.Groups[1].Value;
    }

    /// <summary>Waits for the title to report a field value or the focused element.</summary>
    internal void Expect(string expected)
    {
        PrivateDesktopAttribute.Report($"expect {expected}");
        Assert.That(() => Title, Does.Contain($" {expected}").After(5).Seconds.PollEvery(20).MilliSeconds);
    }

    internal string Type(string text, int? element = null)
    {
        var arguments = new JsonObject { ["text"] = text };
        if (element is { } index)
        {
            arguments["element_index"] = index;
        }

        return Call("type_text", arguments.ToJsonString()).Text;
    }

    internal string Paste(string text, int? element = null)
    {
        desktop.Call("copy", new JsonObject { ["text"] = text }.ToJsonString());
        return Call("paste", element is null ? "{}" : $$"""{"element_index":{{element}}}""").Text;
    }

    internal string Press(string key)
    {
        return Call("press_key", $$"""{"key":"{{key}}"}""").Text;
    }

    internal string Click(int element, int count = 1)
    {
        return Call("click", $$"""{"element_index":{{element}},"click_count":{{count}}}""").Text;
    }

    /// <summary>Clicks a control by coordinates without passing its identity to the tool.</summary>
    internal string ClickPlace(string control, int count = 1)
    {
        var point = FindPoint(control);
        return Call("click", $$"""{"x":{{point.X}},"y":{{point.Y}},"click_count":{{count}}}""").Text;
    }

    internal ToolResult TypeAt(string control, string text)
    {
        var point = FindPoint(control);
        var arguments = new JsonObject { ["x"] = point.X, ["y"] = point.Y, ["text"] = text };
        return Call("type_text", arguments.ToJsonString());
    }

    internal string CallBatch(params (string Tool, string Arguments)[] steps)
    {
        var calls = steps.Select(step =>
        {
            var arguments = JsonNode.Parse(step.Arguments)!;
            arguments["window"] = window.ToInt64();
            return new JsonObject { ["tool"] = step.Tool, ["arguments"] = arguments };
        });
        return desktop.Call("batch", new JsonObject { ["steps"] = new JsonArray([.. calls]) }.ToJsonString()).Text;
    }

    internal ToolResult Call(string tool, [StringSyntax(StringSyntaxAttribute.Json)] string arguments)
    {
        return desktop.Call(window, tool, arguments);
    }

    private PixelPoint FindPoint(string control)
    {
        Find(control);
        var look = Call("get_window_state", """{"include_screenshot":false}""");
        var point = Regex.Match(look.FindLine(control), @"@(\d+),(\d+)$");
        Assert.That(point.Success, Is.True, look.Text);
        return new PixelPoint(
            int.Parse(point.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(point.Groups[2].Value, CultureInfo.InvariantCulture));
    }
}
