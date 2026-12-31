using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

using Whippoorwill.Abstractions;

namespace Whippoorwill.App;

internal static class WhippoorwillEnvironment
{
    private static readonly (string Key, string Variable, Action<WhippoorwillOptions, string?> Apply)[] Settings =
    [
        ("traceDirectory", "WHIPPOORWILL_TRACE_DIR", (options, value) => options.TraceDirectory = value),
        ("screenshot:maxDimension", "WHIPPOORWILL_MAX_IMAGE_DIMENSION", ApplyMaxDimension),
        ("cursor:speed", "WHIPPOORWILL_CURSOR_SPEED", ApplySpeed),
        ("cursor:idleHideMs", "WHIPPOORWILL_CURSOR_IDLE_HIDE_MS", ApplyIdleHide),
        ("cursor:showLabel", "WHIPPOORWILL_CURSOR_LABEL", ApplyShowLabel)
    ];

    internal static void Configure(WhippoorwillOptions options)
    {
        var path = Path.Combine(WhippoorwillPaths.AppDataDirectory, "config.json");
        Configure(options, path, Environment.GetEnvironmentVariable);
    }

    internal static void Configure(WhippoorwillOptions options, string path, Func<string, string?> getVariable)
    {
        var file = ReadFile(path);
        foreach (var (key, variable, apply) in Settings)
        {
            if (TryFind(file, key, out var value))
            {
                apply(options, value);
            }

            if (getVariable(variable) is { } overridden)
            {
                apply(options, overridden);
            }
        }
    }

    private static JsonObject? ReadFile(string path)
    {
        var names = new JsonNodeOptions { PropertyNameCaseInsensitive = true };
        var format = new JsonDocumentOptions
        {
            AllowDuplicateProperties = false,
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        };
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path), names, format) as JsonObject : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // A malformed settings file must not prevent startup.
            return null;
        }
    }

    /// <summary>Resolves colon-separated keys through nested settings objects.</summary>
    private static bool TryFind(JsonObject? file, string key, out string? value)
    {
        JsonNode? node = file;
        foreach (var name in key.Split(':'))
        {
            if (node is not JsonObject parent || !parent.TryGetPropertyValue(name, out node))
            {
                value = null;
                return false;
            }
        }

        value = node?.ToString();
        return true;
    }

    private static void ApplyMaxDimension(WhippoorwillOptions options, string? value)
    {
        if (value is null)
        {
            options.MaxImageDimension = null;
        }
        else if (int.TryParse(value, CultureInfo.InvariantCulture, out var pixels))
        {
            options.MaxImageDimension = pixels <= 0 ? null : Math.Clamp(pixels, 256, 16384);
        }
    }

    private static void ApplySpeed(WhippoorwillOptions options, string? value)
    {
        if (double.TryParse(value, CultureInfo.InvariantCulture, out var speed) && speed > 0)
        {
            options.Cursor.Speed = Math.Clamp(speed, 0.1, 10);
        }
    }

    private static void ApplyIdleHide(WhippoorwillOptions options, string? value)
    {
        if (int.TryParse(value, CultureInfo.InvariantCulture, out var milliseconds) && milliseconds > 0)
        {
            options.Cursor.IdleHideMs = Math.Clamp(milliseconds, 500, 120000);
        }
    }

    private static void ApplyShowLabel(WhippoorwillOptions options, string? value)
    {
        options.Cursor.ShowLabel = value == "1" || (bool.TryParse(value, out var show) && show);
    }
}
