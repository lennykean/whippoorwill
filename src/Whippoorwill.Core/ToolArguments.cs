using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

/// <summary>Derives the tool schema and argument validation from the same request type.</summary>
internal static class ToolArguments<T>
    where T : class
{
    private static readonly JsonTypeInfo<T> Type =
        (JsonTypeInfo<T>)ToolJsonContext.Default.GetTypeInfo(typeof(T))!;

    internal static JsonElement Schema { get; } = CreateSchema();

    internal static T Read(JsonElement arguments)
    {
        var names = Schema.GetProperty("properties").EnumerateObject().Select(property => property.Name).ToArray();
        var given = arguments.ValueKind == JsonValueKind.Object
            ? [.. arguments.EnumerateObject().Select(property => property.Name)]
            : Array.Empty<string>();
        if (given.Except(names).FirstOrDefault() is { } unknown)
        {
            throw Reject($"There is no argument {unknown}, only {string.Join(", ", names)}.");
        }

        if (Schema.TryGetProperty("required", out var required) &&
            required.EnumerateArray().Select(name => name.GetString()).Except(given).FirstOrDefault() is { } missing)
        {
            throw Reject($"{missing} is missing.");
        }

        T request;
        try
        {
            request = given.Length == 0 ? JsonSerializer.Deserialize("{}", Type)! : arguments.Deserialize(Type)!;
        }
        catch (JsonException e)
        {
            var name = e.Path?.Split('.', '[').ElementAtOrDefault(1);
            throw Reject(name is not null && Schema.GetProperty("properties").TryGetProperty(name, out var schema)
                ? $"{name} does not fit {schema.GetRawText()}."
                : "The arguments are no valid JSON object.");
        }
        catch (ArgumentException)
        {
            throw Reject("An argument is there twice.");
        }

        foreach (var property in Type.Properties)
        {
            var value = property.Get!(request);
            if (value is not null && FindRules(property).FirstOrDefault(rule => !rule.IsValid(value)) is { } broken)
            {
                throw Reject(broken.FormatErrorMessage(property.Name));
            }
        }

        return request;
    }

    private static ToolException Reject(string detail)
    {
        return new ToolException(ToolErrors.InvalidArguments, detail);
    }

    private static ValidationAttribute[] FindRules(JsonPropertyInfo property)
    {
        var rules = property.AttributeProvider?.GetCustomAttributes(typeof(ValidationAttribute), inherit: true);
        return rules as ValidationAttribute[] ?? [];
    }

    private static JsonElement CreateSchema()
    {
        var options = new JsonSchemaExporterOptions { TransformSchemaNode = Complete };
        var schema = Type.GetJsonSchemaAsNode(options);
        return JsonElement.Parse(schema.ToJsonString());
    }

    /// <summary>Compacts the generated schema and adds the request's validation constraints.</summary>
    private static JsonNode Complete(JsonSchemaExporterContext context, JsonNode node)
    {
        if (node is not JsonObject schema)
        {
            return node;
        }

        schema.Remove("additionalProperties");
        schema.Remove("pattern");
        if (schema["type"] is JsonArray types)
        {
            schema["type"] = types.Select(type => (string?)type).Last(type => type is not "null")!;
        }

        if (schema["enum"] is JsonArray values)
        {
            values.RemoveAll(value => value is null);
            schema["type"] = "string";
        }

        if (schema["default"]?.ToJsonString() is null or "false" or "0")
        {
            schema.Remove("default");
        }

        if (context.PropertyInfo is not { } property)
        {
            return schema;
        }

        foreach (var range in FindRules(property).OfType<RangeAttribute>())
        {
            schema["minimum"] = (int)range.Minimum;
            schema["maximum"] = (int)range.Maximum;
        }

        var descriptions = property.AttributeProvider?.GetCustomAttributes(typeof(DescriptionAttribute), inherit: true);
        if (descriptions is [DescriptionAttribute text, ..])
        {
            schema["description"] = text.Description;
        }

        return schema;
    }
}
